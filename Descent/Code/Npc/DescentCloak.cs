using System;

namespace Descent;

// Eight belief slots belong to the cloaked actor, never to the global mount.
public sealed partial class DescentCloak : Component
{
	[Sync( SyncFlags.FromHost )] private float Until { get; set; }
	internal float Remaining => Until - Time.Now;
	bool _dropsEnabled;
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Until <= 0 ) return;
		// Lua clears on the powerups convar's falling edge. A map or menu
		// pickup remains usable when random drops were already off.
		if ( Time.Now >= Until || (_dropsEnabled && !DescentDrop.Drops) ||
			GetComponent<IDamageable>() is not { Health: > 0 } ) { Clear(); return; }
		_dropsEnabled = DescentDrop.Drops;
		if ( GameObject.Parent != _parent ) UpdateHull();
	}

	(Vector3 Position, float Time)[] _beliefs;
	// AI.C leaves the most recently selected belief for CNTRLCEN.C.
	Vector3 _lastBelief;
	internal static Vector3? ReactorBelief( GameObject actor ) =>
		IsCloaked( actor ) ? actor.GetComponent<DescentCloak>()._lastBelief : null;
	internal static bool Collect( GameObject actor )
	{
		if ( !Networking.IsHost || actor.GetComponent<IDamageable>() is not { Health: > 0 } ) return false;
		var cloak = actor.GetComponent<DescentCloak>();
		bool added = !cloak.IsValid();
		if ( added ) cloak = actor.AddComponent<DescentCloak>();
		if ( !cloak.Apply() ) return false;
		if ( added && actor.Network.Active ) actor.Network.Refresh( cloak );
		return true;
	}

	public bool Apply()
	{
		if ( !Networking.IsHost || Until > Time.Now || GetComponent<IDamageable>() is not { Health: > 0 } ) return false;
		_dropsEnabled = DescentDrop.Drops;
		Until = Time.Now + 30;
		GameObject.Tags.Add( "descent_cloaked" );
		UpdateHull();
		RefreshBelief( GameObject );
		return true;
	}

	public void Clear()
	{
		if ( !Networking.IsHost ) return;
		Until = 0;
		GameObject.Tags.Remove( "descent_cloaked" );
		_beliefs = null;
		if ( _hull.IsValid() ) _hull.Tags.Remove( "descent_cloaked" );
		_parent = _hull = null;
		Restore();
	}

	// The pilot owns the timer. The hull can be the actual target on a dedicated server.
	GameObject _parent, _hull;
	void UpdateHull()
	{
		if ( _hull.IsValid() ) _hull.Tags.Remove( "descent_cloaked" );
		_parent = GameObject.Parent;
		var body = DescentRobot.Body( GameObject );
		_hull = body != GameObject ? body : null;
		if ( _hull.IsValid() ) _hull.Tags.Add( "descent_cloaked" );
	}

	// Lua scopes the override to a draw. Keep track of only our own writes
	// so loading a model or changing a weapon skin cannot lose its new state.
	struct Part
	{
		public ModelRenderer Renderer;
		public Color Tint, AppliedTint;
		public Material Material, AppliedMaterial;

		public void Read()
		{
			if ( Renderer.Tint != AppliedTint ) Tint = Renderer.Tint;
			if ( Renderer.MaterialOverride != AppliedMaterial ) Material = Renderer.MaterialOverride;
		}
	}

	readonly List<Part> _parts = [];
	Action<ModelRenderer> _visit;
	int _seen;

	void Restore( int start = 0 )
	{
		for ( int i = start; i < _parts.Count; i++ )
		{
			var part = _parts[i];
			if ( !part.Renderer.IsValid() ) continue;
			part.Read();
			Shade( part.Renderer, part.Tint, part.Material );
		}
		if ( start < _parts.Count ) _parts.RemoveRange( start, _parts.Count - start );
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost && Until > 0 ) Clear();
		else Restore();
	}

	void Visit( ModelRenderer renderer )
	{
		if ( _seen < _parts.Count && _parts[_seen].Renderer != renderer ) Restore( _seen );
		if ( _seen == _parts.Count )
			_parts.Add( new Part { Renderer = renderer, Tint = renderer.Tint, Material = renderer.MaterialOverride } );
		_seen++;
	}

	void Capture( GameObject root )
	{
		root.Components.ForEach<ModelRenderer>( "DescentCloak", true, _visit ??= Visit );
		foreach ( var child in root.Children ) Capture( child );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless ) return;
		if ( Until <= 0 || Until <= Time.Now || GetComponent<IDamageable>() is not { Health: > 0 } )
		{
			if ( _parts.Count != 0 ) Restore();
			return;
		}
		var body = DescentRobot.Body( GameObject );
		var active = GetComponent<BaseInventoryComponent>()?.ActiveItem as BaseCombatWeapon;
		var view = !IsProxy && active.IsValid() ? active.ViewModel : null;
		var weapon = active.IsValid() ? active.WorldModel : null;
		// Hands can arrive under an existing viewmodel, or leave it independently.
		_seen = 0;
		if ( body == GameObject )
		{
			Capture( body );
			bool externalView = view.IsValid() && view != body && !body.IsDescendant( view );
			bool externalWeapon = weapon.IsValid() && weapon != body && !body.IsDescendant( weapon );
			if ( externalView && !(externalWeapon && weapon != view && weapon.IsDescendant( view )) ) Capture( view );
			if ( externalWeapon && !(externalView && (weapon == view || view.IsDescendant( weapon ))) ) Capture( weapon );
		}
		else if ( body.GetComponent<ModelRenderer>() is { } hull ) Visit( hull );
		Restore( _seen );
		float remaining = Until - Time.Now;
		float transition = Math.Clamp( MathF.Min( 30 - remaining, remaining ), 0, 2 );
		float level = transition < 2 ? MathF.Floor( (transition - 1) * 28 ) : Pulse( Time.Now );
		var black = Color.Black.WithAlpha( 1 - level / 33 );
		var cloakMaterial = transition < 1 ? null : GameMount.Current?.CloakMaterial;
		for ( int i = 0; i < _parts.Count; i++ )
		{
			var part = _parts[i];
			part.Read();
			part.AppliedTint = transition < 1 ? (part.Tint * (1 - transition)).WithAlpha( part.Tint.a ) : black;
			part.AppliedMaterial = transition < 1 ? part.Material : cloakMaterial;
			Shade( part.Renderer, part.AppliedTint, part.AppliedMaterial );
			_parts[i] = part;
		}
	}

	internal static int Pulse( float now )
	{
		int phase = (int)(now * 12) % 8;
		return 28 - Math.Min( phase, 8 - phase );
	}

	internal static void Shade( ModelRenderer renderer, Color tint, Material material )
	{
		if ( renderer.MaterialOverride != material ) renderer.MaterialOverride = material;
		if ( renderer.Tint != tint ) renderer.Tint = tint;
	}

	// Lua tests Alive() at query time, including the interval before host cleanup.
	internal static bool IsCloaked( GameObject actor ) => actor.IsValid()
		&& actor.GetComponent<DescentCloak>() is { Until: > 0 } cloak
		&& cloak.Until > Time.Now && actor.GetComponent<IDamageable>() is { Health: > 0 };
	internal static void RefreshBelief( GameObject actor )
	{
		if ( !IsCloaked( actor ) ) return;
		var cloak = actor.GetComponent<DescentCloak>();
		cloak._beliefs ??= new (Vector3, float)[8];
		cloak._lastBelief = DescentRobot.AimCenter( actor );
		Array.Fill( cloak._beliefs, (cloak._lastBelief, Time.Now) );
	}
	internal static Vector3? GetBelief( DescentRobot robot, GameObject actor )
	{
		if ( !IsCloaked( actor ) ) return null;
		return actor.GetComponent<DescentCloak>().Belief( robot.EntIndex );
	}

	Vector3 Belief( int index )
	{
		if ( _beliefs is null ) RefreshBelief( GameObject );
		ref var belief = ref _beliefs[index & 7];
		float elapsed = Time.Now - belief.Time;
		if ( elapsed > 2 ) belief = (belief.Position + Vector3.Random.Normal * (80 * elapsed), Time.Now);
		_lastBelief = belief.Position;
		return belief.Position;
	}
	internal static bool ShouldSkipRobotShot( DescentRobot robot, GameObject actor )
	{
		if ( !IsCloaked( actor ) ) return false;
		var cloak = actor.GetComponent<DescentCloak>();
		if ( cloak._beliefs is null ) RefreshBelief( actor );
		float elapsed = Time.Now - cloak._beliefs[robot.EntIndex & 7].Time;
		return elapsed > 7.5f && Game.Random.Int( 0, 32767 ) > MathF.Floor( elapsed * 65536 / 30 ) / 2;
	}
}

public sealed partial class DescentRobot
{
	[Sync] public bool Cloaked { get; private set; }
	(Vector3 Point, Vector3 Anchor, float At, float Uncertain)[] _beliefs;

	void SetCloak( bool value )
	{
		if ( Cloaked == value ) return;
		Cloaked = value;
		if ( value ) GameObject.Tags.Add( "descent_cloaked" );
		else GameObject.Tags.Remove( "descent_cloaked" );
		if ( value ) RefreshCloakBelief();
		else { _beliefs = null; TintParts(); }
	}

	void RefreshCloakBelief( GameObject observer = null, bool uncertain = false )
	{
		if ( !Cloaked ) return;
		_beliefs ??= new (Vector3, Vector3, float, float)[8];
		if ( !uncertain ) { Array.Fill( _beliefs, (Center, Center, Time.Now, float.NegativeInfinity) ); return; }
		if ( !observer.IsValid() ) return;
		// A world/prop hit has no observer. The roster's missing-actor
		// sentinel must never alias a real observer's eighth belief slot.
		observer = Actor( observer );
		if ( observer.GetComponent<Sandbox.Npcs.BaseNpc>() is null && observer.GetComponent<PlayerController>() is null ) return;
		int index = Shared.ActorIndex( observer );
		if ( index == int.MaxValue ) return;
		int slot = index & 7;
		if ( Time.Now - _beliefs[slot].Uncertain < 0.25f ) return;
		_beliefs[slot] = (Center + Vector3.Random.Normal * MathF.Max( VisualRadius * 1.15f, 40 ), Center, Time.Now, Time.Now);
	}

	internal Vector3? GetCloakBelief( int observerIndex )
	{
		if ( !Cloaked ) return null;
		if ( _beliefs is null ) RefreshCloakBelief();
		ref var b = ref _beliefs[observerIndex & 7];
		float elapsed = Time.Now - b.At;
		if ( elapsed > 2 )
		{
			float limit = MathF.Max( VisualRadius * 1.5f, 60 );
			var offset = b.Point - b.Anchor + Vector3.Random.Normal * MathF.Min( elapsed * 80, limit );
			b.Point = b.Anchor + (offset.Length > limit ? offset.Normal * limit : offset);
			b.At = Time.Now;
		}
		return b.Point;
	}
}



public partial class GameMount
{
	Material _cloakMaterial;
	internal Material CloakMaterial
	{
		get
		{
			if ( _cloakMaterial is not null ) return _cloakMaterial;
			// Set render flags before the first override is bound. The shader
			// needs the scene behind the silhouette, including in first person.
			_cloakMaterial = Material.Create( "descent_cloak", "shaders/descent_cloak.shader" );
			_cloakMaterial.Attributes.Set( "translucent", 1 );
			_cloakMaterial.Attributes.Set( "bWantsFBCopyTexture", 1 );
			_cloakMaterial.SetFeature( "F_TRANSLUCENT", 1 );
			return _cloakMaterial;
		}
	}
}
