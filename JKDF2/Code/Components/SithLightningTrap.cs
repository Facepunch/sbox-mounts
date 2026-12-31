using System;

namespace SithEngine;

/// <summary>
/// JKDF2 00_lightning.cog: a wall switch arms a trap sector. While armed and occupied, every pulse each ghost
/// emitter fires a +force_lightning bolt (instant hit, 13 damage, 1.5 JKU range) with its fire sound.
/// The switch surface shows cel 1 while armed and plays the button sound on every press.
/// </summary>
[Title( "Sith Lightning Trap" )]
[Category( "Sith Engine" )]
[Icon( "bolt" )]
[Library( "sith_lightning_trap" )]
public sealed class SithLightningTrap : Component, Component.IPressable
{
	[Property] public List<Vector3> EmitterPositions { get; set; } = [];
	[Property] public List<Rotation> EmitterRotations { get; set; } = [];

	[Property] public int SectorIndex { get; set; }
	[Property] public Vector3 BoundsMins { get; set; }
	[Property] public Vector3 BoundsMaxs { get; set; }
	[Property] public List<Vector3> PlaneNormals { get; set; } = [];
	[Property] public List<float> PlaneDistances { get; set; } = [];

	/// <summary>The switch face, split out of the world mesh so its material cel can change.</summary>
	[Property] public ModelRenderer SwitchRenderer { get; set; }
	[Property] public string ButtonSoundUrl { get; set; }
	[Property] public string FireSoundUrl { get; set; }
	[Property] public string BoltModelUrl { get; set; }

	[Property] public float Damage { get; set; } = 13f;
	[Property] public float PulseSeconds { get; set; } = 0.5f;
	[Property] public float Range { get; set; } = 600f;
	[Property] public float AimConeDegrees { get; set; } = 60f;

	[Sync( SyncFlags.FromHost )] public bool Armed { get; set; }

	// +force_ltpeice trail: one piece every 0.075 JKU inside a 0.05 JKU cylinder, 30 degree scatter, 0.25 s life.
	private const float PieceSpacing = 30f;
	private const float PieceRadius = 20f;
	private const float PieceScatterDegrees = 30f;
	private const float PieceLifetime = 0.25f;

	private readonly List<(GameObject Go, TimeUntil Expires)> _pieces = [];
	private readonly List<Vector3> _targets = [];
	private TimeUntil _nextPulse;
	private Model _boltModel;

	public bool Press( Component.IPressable.Event e )
	{
		RequestToggle();
		return true;
	}

	[Rpc.Host]
	private void RequestToggle()
	{
		Armed = !Armed;
		_nextPulse = 0f;
		BroadcastButton();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastButton()
	{
		if ( !Application.IsDedicatedServer )
			SithMount.PlaySoundAtPosition( ButtonSoundUrl, WorldPosition );
	}

	public bool Contains( Vector3 p )
	{
		if ( p.x < BoundsMins.x || p.y < BoundsMins.y || p.z < BoundsMins.z ||
			p.x > BoundsMaxs.x || p.y > BoundsMaxs.y || p.z > BoundsMaxs.z )
			return false;

		int count = Math.Min( PlaneNormals.Count, PlaneDistances.Count );
		for ( int i = 0; i < count; i++ )
		{
			if ( Vector3.Dot( PlaneNormals[i], p ) - PlaneDistances[i] < -0.5f )
				return false;
		}

		return count > 0;
	}

	protected override void OnUpdate()
	{
		if ( SwitchRenderer.IsValid() && SwitchRenderer.SceneObject.IsValid() )
			SwitchRenderer.SceneObject.Attributes.Set( "CelIndex", Armed ? 1f : 0f );

		for ( int i = _pieces.Count - 1; i >= 0; i-- )
		{
			var (go, expires) = _pieces[i];
			if ( !go.IsValid() )
			{
				_pieces.RemoveAt( i );
				continue;
			}

			if ( expires )
			{
				go.Destroy();
				_pieces.RemoveAt( i );
				continue;
			}

			go.WorldRotation *= Rotation.FromRoll( 360f * Time.Delta );
		}

		if ( !Networking.IsHost || !Armed || !_nextPulse )
			return;

		CollectTargets();
		if ( _targets.Count == 0 )
			return;

		_nextPulse = PulseSeconds;
		for ( int i = 0; i < EmitterPositions.Count; i++ )
			FireEmitter( EmitterPositions[i], i < EmitterRotations.Count ? EmitterRotations[i] : Rotation.Identity );
	}

	protected override void OnDisabled()
	{
		foreach ( var (go, _) in _pieces )
		{
			if ( go.IsValid() )
				go.Destroy();
		}

		_pieces.Clear();
	}

	/// <summary>Body centres of every living player and NPC standing in the trap sector.</summary>
	private void CollectTargets()
	{
		_targets.Clear();

		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.IsValid() || pc.Components.Get<Component.IDamageable>() is not { Health: >= 1f } )
				continue;

			var centre = pc.WorldPosition + Vector3.Up * (pc.CurrentHeight * 0.5f);
			if ( Contains( centre ) )
				_targets.Add( centre );
		}

		foreach ( var npc in Scene.GetAllComponents<SithNpc>() )
		{
			if ( !npc.IsValid() || npc.Health <= 0f )
				continue;

			var centre = npc.WorldPosition + Vector3.Up * 36f;
			if ( Contains( centre ) )
				_targets.Add( centre );
		}
	}

	private void FireEmitter( Vector3 origin, Rotation rotation )
	{
		// FireProjectile auto-aim: the nearest target inside the cone, otherwise straight ahead.
		var dir = rotation.Forward;
		float best = float.MaxValue;
		float minDot = MathF.Cos( AimConeDegrees * MathF.PI / 180f );
		foreach ( var target in _targets )
		{
			var to = target - origin;
			float dist = to.Length;
			if ( dist < 1f || dist > Range || dist >= best || Vector3.Dot( to / dist, rotation.Forward ) < minDot )
				continue;

			best = dist;
			dir = to / dist;
		}

		var end = origin + dir * Range;
		var tr = Scene.Trace.Ray( origin, end ).Radius( 2f ).Run();
		if ( tr.Hit )
		{
			end = tr.HitPosition;
			var victim = tr.GameObject?.Components.Get<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors );
			if ( victim is not null )
			{
				var info = new DamageInfo( Damage, GameObject, GameObject ) { Position = end, Origin = origin };
				info.Tags.Add( "shock" );
				victim.OnDamage( info );
			}
		}

		BroadcastBolt( origin, end );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	private void BroadcastBolt( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer )
			return;

		SithMount.PlaySoundAtPosition( FireSoundUrl, from );

		_boltModel ??= string.IsNullOrWhiteSpace( BoltModelUrl ) ? null : Model.Load( BoltModelUrl );
		if ( _boltModel is null || _boltModel.IsError )
			return;

		var delta = to - from;
		float length = delta.Length;
		if ( length < 1f )
			return;

		var dir = delta / length;
		var aim = Rotation.LookAt( dir, MathF.Abs( dir.z ) > 0.95f ? Vector3.Forward : Vector3.Up );
		for ( float d = PieceSpacing * 0.5f; d < length; d += PieceSpacing )
		{
			float angle = Game.Random.Float( 0f, 360f );
			float radius = Game.Random.Float( 0f, PieceRadius );
			var offset = aim * (Rotation.FromRoll( angle ) * Vector3.Left) * radius;
			var scatter = Rotation.From(
				Game.Random.Float( -PieceScatterDegrees, PieceScatterDegrees ),
				Game.Random.Float( -PieceScatterDegrees, PieceScatterDegrees ),
				Game.Random.Float( 0f, 360f ) );

			var go = new GameObject( true, "Lightning" )
			{
				WorldPosition = from + dir * d + offset,
				WorldRotation = aim * scatter,
				Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked
			};
			go.AddComponent<ModelRenderer>().Model = _boltModel;
			_pieces.Add( (go, PieceLifetime) );
		}
	}
}
