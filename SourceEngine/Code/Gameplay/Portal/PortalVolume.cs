using System;

namespace Source1.Portals;

/// <summary>
/// Portal's brush volumes that affect portals: trigger_portal_cleanser (the fizzler), func_noportal_volume and
/// func_portal_bumper. The fizzler also acts on objects that touch it.
/// </summary>
[Title( "Portal Volume" )]
[Category( "Portal" )]
public sealed class PortalVolume : Component, IMapInput
{
	public enum Kinds
	{
		/// <summary>trigger_portal_cleanser: stops portal shots, fizzles a passing player's portals, dissolves props.</summary>
		Cleanser,
		/// <summary>func_noportal_volume: no portal may overlap it.</summary>
		NoPortal,
		/// <summary>func_portal_bumper: portals are nudged off it, softly.</summary>
		Bumper
	}

	/// <summary>Objects that can safely pass through a cleanser.</summary>
	static readonly string[] NonCleansable = ["func_door", "func_door_rotating", "prop_door_rotating", "func_tracktrain", "env_ghostanimating", "prop_energy_ball"];

	[Property] public Kinds Kind { get; set; }

	/// <summary>The brush's bounds, relative to this object.</summary>
	[Property] public BBox Bounds { get; set; }

	[Property, Sync( SyncFlags.FromHost )] public bool Active { get; set; } = true;

	[Property] public Doo OnDissolve { get; set; }
	[Property] public Doo OnFizzle { get; set; }
	[Property] public Doo OnDissolveBox { get; set; }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" or "activate" when parameter.Length == 0 => this.Call( nameof( TurnOn ) ),
		"disable" or "deactivate" when parameter.Length == 0 => this.Call( nameof( TurnOff ) ),
		"toggle" when parameter.Length == 0 => this.Call( nameof( Toggle ) ),
		_ => null
	};

	public void TurnOn() => Active = true;
	public void TurnOff() => Active = false;
	public void Toggle() => Active = !Active;

	public static IEnumerable<PortalVolume> All( Scene scene, Kinds kind ) =>
		scene.GetAllComponents<PortalVolume>().Where( v => v.Kind == kind && v.Active && v.GameObject.Active );

	/// <summary>Where a segment first enters this volume, as a fraction along it, with the face's normal.</summary>
	public bool Intersect( Vector3 from, Vector3 to, out float fraction, out Vector3 normal, out bool startInside )
	{
		fraction = 1;
		normal = default;
		var a = WorldTransform.PointToLocal( from );
		var b = WorldTransform.PointToLocal( to );
		var delta = b - a;
		startInside = Bounds.Contains( a );
		float enter = 0, exit = 1;
		var axis = -1;
		var sign = 0f;
		for ( var i = 0; i < 3; i++ )
		{
			if ( MathF.Abs( delta[i] ) < 1e-6f )
			{
				if ( a[i] < Bounds.Mins[i] || a[i] > Bounds.Maxs[i] ) return false;
				continue;
			}
			var t1 = (Bounds.Mins[i] - a[i]) / delta[i];
			var t2 = (Bounds.Maxs[i] - a[i]) / delta[i];
			var s = -1f;
			if ( t1 > t2 ) { (t1, t2) = (t2, t1); s = 1; }
			if ( t1 > enter ) { enter = t1; axis = i; sign = s; }
			exit = MathF.Min( exit, t2 );
			if ( enter > exit ) return false;
		}
		fraction = enter;
		if ( axis >= 0 )
		{
			var local = Vector3.Zero;
			local[axis] = sign;
			normal = WorldRotation * local;
		}
		return true;
	}

	/// <summary>Whether an oriented box overlaps this volume.</summary>
	public bool Overlaps( Transform box, BBox extents )
	{
		// Separating axes: each box's three axes; edge cross products are unnecessary for this coarse use.
		var mine = WorldTransform;
		var corners = extents.Corners.Select( c => mine.PointToLocal( box.PointToWorld( c ) ) ).ToArray();
		if ( !BBox.FromPoints( corners ).Overlaps( Bounds ) ) return false;
		var theirs = Bounds.Corners.Select( c => box.PointToLocal( mine.PointToWorld( c ) ) ).ToArray();
		return BBox.FromPoints( theirs ).Overlaps( extents );
	}

	protected override void OnFixedUpdate()
	{
		if ( Kind != Kinds.Cleanser || !Active || !Networking.IsHost ) return;
		var area = Bounds.Transform( WorldTransform );
		HashSet<GameObject> seen = null;
		foreach ( var found in Scene.FindInPhysics( area ) )
		{
			var root = found.GetComponentInParent<PlayerController>()?.GameObject ?? found.GetComponentInParent<Rigidbody>()?.GameObject;
			if ( !root.IsValid() || !(seen ??= []).Add( root ) ) continue;
			if ( !Inside( root ) ) continue;
			if ( root.GetComponent<PlayerController>() is { } player ) FizzlePortals( player );
			else if ( root.GetComponent<Rigidbody>() is { } body ) Dissolve( body );
		}
	}

	bool Inside( GameObject go )
	{
		var bounds = go.GetComponent<Rigidbody>()?.PhysicsBody is { IsValid: true } physics ? physics.GetBounds() : go.GetBounds();
		return BBox.FromPoints( bounds.Corners.Select( c => WorldTransform.PointToLocal( c ) ) ).Overlaps( Bounds );
	}

	/// <summary>Players lose both portals when they touch a cleanser.</summary>
	void FizzlePortals( PlayerController player )
	{
		var fizzled = false;
		foreach ( var gun in player.GameObject.Root.GetComponentsInChildren<PortalGun>( true ) )
			fizzled |= gun.FizzleFromCleanser();
		if ( fizzled ) RunDoo( OnFizzle, c => c.SetArgument( "user", player.GameObject ) );
	}

	/// <summary>Other objects float away and dissolve.</summary>
	void Dissolve( Rigidbody body )
	{
		var go = body.GameObject;
		if ( go.Tags.Has( PortalSurface.ShadowTag ) || go.Tags.Has( PortalSurface.FrameTag ) || go.GetComponent<Hl2.CombineBallDissolve>().IsValid() ) return;
		if ( NonCleansable.Any( c => go.Tags.Has( ActivatorFilter.ClassTag + c ) ) ) return;
		if ( go.GetComponent<PortalGun>().IsValid() ) return;

		if ( go.Name.Contains( "box", StringComparison.OrdinalIgnoreCase ) ) RunDoo( OnDissolveBox, c => c.SetArgument( "user", go ) );
		body.Gravity = false;
		body.Velocity *= 0.5f;
		body.AngularVelocity += body.WorldRotation.Up * 20f.DegreeToRadian();
		go.Tags.Add( "debris" );
		go.Tags.Add( "nocollide_props" );
		go.AddComponent<Hl2.CombineBallDissolve>().Begin();
		RunDoo( OnDissolve, c => c.SetArgument( "user", go ) );
	}
}
