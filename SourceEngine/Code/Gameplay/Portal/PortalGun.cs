using System;
using Result = Source1.Portals.PortalPlacement.Result;

namespace Source1.Portals;

/// <summary>
/// weapon_portalgun: primary fire places the blue portal and secondary fire the orange one on the static surface
/// it's aimed at, fitted onto the surface the way Portal nudges a shot that overlaps an edge. Reload fizzles both.
/// </summary>
[Title( "Portal Gun" )]
[Category( "Portal" )]
public sealed partial class PortalGun : Weapon
{
	public PortalGun()
	{
		AttackDamageTags = [];
	}

	const float Range = 56755.84f;
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => [("fizzle", false)];

	/// <summary>Which mount the portal sounds, textures and particles come from.</summary>
	[Property] public string MountName { get; set; } = "portal";

	[Sync( SyncFlags.FromHost )] public bool BluePlaced { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 BluePosition { get; private set; }
	[Sync( SyncFlags.FromHost )] public Rotation BlueRotation { get; private set; }
	[Sync( SyncFlags.FromHost )] public int BlueSerial { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool OrangePlaced { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 OrangePosition { get; private set; }
	[Sync( SyncFlags.FromHost )] public Rotation OrangeRotation { get; private set; }
	[Sync( SyncFlags.FromHost )] public int OrangeSerial { get; private set; }

	[Property, Sync( SyncFlags.FromHost )] public bool CanFireBlue { get; set; } = true;
	[Property, Sync( SyncFlags.FromHost )] public bool CanFireOrange { get; set; } = true;

	PortalSurface _blue, _orange;
	int _blueSeen, _orangeSeen;
	int _blueShot, _orangeShot;

	protected override void OnStart()
	{
		base.OnStart();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	protected override void OnDestroy()
	{
		if ( _blue.IsValid() ) _blue.GameObject.Destroy();
		if ( _orange.IsValid() ) _orange.GameObject.Destroy();
		base.OnDestroy();
	}

	public override bool CanReload() => false;

	protected override void OnControl()
	{
		base.OnControl();
		if ( Input.Pressed( "reload" ) && (BluePlaced || OrangePlaced) ) Fizzle();
	}

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		if ( CanFireBlue ) Shoot( false );
	}

	public override void SecondaryAttack()
	{
		SetNextFire( PrimaryDelay );
		if ( CanFireOrange ) Shoot( true );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Shoot( bool orange )
	{
		var aim = AimRay;
		if ( PortalPlacement.NearPortal( Scene, aim ) is { } near )
		{
			_ = Fire( orange, aim, near.WorldPosition, near.WorldPosition, near.WorldRotation, Result.Near, near.Linked );
			return;
		}
		var end = aim.Position + aim.Forward * Range;
		var hit = Trace( aim.Position, end ).Run();
		// Portal's shot carries on through pass-through surfaces (the orange light strips).
		for ( var i = 0; i < 4 && hit.Hit && (PortalSurfaceFlags.At( Scene, hit.HitPosition, hit.Normal ) & PortalSurfaceFlags.PassThrough) != 0; i++ )
			hit = Trace( hit.HitPosition + aim.Forward * 2, end ).Run();

		// A fizzler in the way eats the shot.
		var shotEnd = hit.Hit ? hit.HitPosition : end;
		foreach ( var cleanser in PortalVolume.All( Scene, PortalVolume.Kinds.Cleanser ) )
		{
			if ( !cleanser.Intersect( aim.Position, shotEnd, out var fraction, out var normal, out var inside ) || inside ) continue;
			var at = aim.Position + (shotEnd - aim.Position) * fraction;
			var facing = PortalPlacement.Orientation( normal.IsNearZeroLength ? -aim.Forward : normal, aim.Forward );
			_ = Fire( orange, aim, at, at, facing, Result.Cleanser );
			return;
		}

		var position = shotEnd;
		var rotation = PortalPlacement.Orientation( hit.Hit ? hit.Normal : -aim.Forward, aim.Forward );
		var result = hit.Hit && Portalable( hit )
			? Placement( orange ).Verify( ref position, rotation, h => Portalable( h ) )
			: Result.BadSurface;
		_ = Fire( orange, aim, shotEnd, result == Result.Success ? position : shotEnd, rotation, result );
	}

	async Task Fire( bool orange, Ray aim, Vector3 hit, Vector3 end, Rotation rotation, Result result, PortalSurface exit = null )
	{
		// Time the shot to the trace, even when placement nudges the endpoint.
		var basis = Rotation.LookAt( aim.Forward );
		var start = aim.Position + basis.Forward * 30 + basis.Right * 4 - basis.Up * 5;
		var delay = start.Distance( hit ) / 3000;
		LastFired = orange ? 2 : 1;
		var shot = orange ? ++_orangeShot : ++_blueShot;
		ShotEffects( orange, start, aim.Forward, end, delay, Game.Random.Next() );
		await GameTask.DelaySeconds( delay );
		if ( !IsValid || shot != (orange ? _orangeShot : _blueShot) ) return;
		if ( result == Result.Near )
		{
			if ( exit.IsValid() && exit.Active ) FailedPlacement( orange, exit.WorldPosition, exit.WorldRotation, (byte)result );
			return;
		}
		if ( result != Result.BadSurface ) result = Placement( orange ).CheckArrival( end, rotation, result );
		if ( result != Result.Success )
		{
			FailedPlacement( orange, end, rotation, (byte)result );
			return;
		}

		if ( orange )
		{
			OrangePosition = end;
			OrangeRotation = rotation;
			OrangePlaced = true;
			OrangeSerial++;
		}
		else
		{
			BluePosition = end;
			BlueRotation = rotation;
			BluePlaced = true;
			BlueSerial++;
		}
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Fizzle() => FizzleFromCleanser();

	/// <summary>Fizzle both portals when the player enters a cleanser. Host only.</summary>
	public bool FizzleFromCleanser()
	{
		if ( !Networking.IsHost ) return false;
		_blueShot++;
		_orangeShot++;
		if ( !BluePlaced && !OrangePlaced ) return false;
		BluePlaced = OrangePlaced = false;
		BlueSerial++;
		OrangeSerial++;
		FizzleEffects();
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShotEffects( bool orange, Vector3 start, Vector3 direction, Vector3 end, float delay, int seed )
	{
		Sounds.PlayWeaponSound( this, orange ? "double_shot" : "single_shot", seed );
		(WeaponModel as ViewModel)?.OnThrow( "fire1" );
		if ( Owner is { IsProxy: false, ThirdPerson: false } && !Application.IsDedicatedServer )
			ViewPunch.Apply( Owner, new Angles( Game.Random.Float( -1, -0.5f ), Game.Random.Float( -0.5f, 0.5f ), 0 ), reset: false );
		if ( !Application.IsDedicatedServer ) PortalBlast.Spawn( MountName, orange, start, direction, end, delay );
	}

	// Use the portal's up as particle forward, with particle Z pointing out of the surface.
	static Transform Impact( Vector3 position, Rotation rotation ) =>
		new( position + rotation.Forward, Rotation.LookAt( rotation.Up, rotation.Forward ) );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void FailedPlacement( bool orange, Vector3 end, Rotation rotation, byte failure )
	{
		if ( Application.IsDedicatedServer ) return;
		var result = (Result)failure;
		var effect = orange ? "portal_2" : "portal_1";
		var at = result == Result.Near ? new Transform( end + rotation.Forward * 16, rotation ) : Impact( end, rotation );
		MountedEffects.Spawn( $"{effect}_{result.ToString().ToLowerInvariant()}", at, MountName );
		if ( result == Result.NoFit ) return;
		if ( Sounds.Sound( "Portal.fizzle_invalid_surface", MountName ) is { } sound ) Sound.Play( sound, end );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void FizzleEffects()
	{
		(WeaponModel as ViewModel)?.OnThrow( "fizzle" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Application.IsDedicatedServer ) UpdateGlow();
		UpdatePortal( ref _blue, ref _blueSeen, false, BluePlaced, BluePosition, BlueRotation, BlueSerial );
		UpdatePortal( ref _orange, ref _orangeSeen, true, OrangePlaced, OrangePosition, OrangeRotation, OrangeSerial );
		if ( _blue.IsValid() && _blue.Active && _orange.IsValid() && _orange.Active )
			_blue.Link( _orange );
	}

	/// <summary>Builds this client's copy of a portal from the host's placement, with its open and close effects.</summary>
	void UpdatePortal( ref PortalSurface surface, ref int seen, bool orange, bool placed, Vector3 position, Rotation rotation, int serial )
	{
		if ( seen == serial && (surface.IsValid() && surface.Active) == placed ) return;
		var changed = seen != serial;
		seen = serial;
		var color = orange ? "red" : "blue";
		var effects = orange ? "portal_2" : "portal_1";

		if ( surface.IsValid() && surface.Active && changed )
		{
			// The old spot closes whether the portal moved or was fizzled.
			var old = surface.WorldTransform;
			if ( !Application.IsDedicatedServer )
			{
				MountedEffects.Spawn( $"{effects}_close", Impact( old.Position, old.Rotation ), MountName );
				if ( Sounds.Sound( $"Portal.close_{color}", MountName ) is { } close ) Sound.Play( close, old.Position );
			}
		}

		if ( !placed )
		{
			if ( surface.IsValid() ) surface.GameObject.Enabled = false;
			return;
		}

		if ( !surface.IsValid() )
		{
			var go = new GameObject( false, orange ? "Orange portal" : "Blue portal" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.NetworkMode = NetworkMode.Never;
			surface = go.AddComponent<PortalSurface>();
			surface.IsSecondary = orange;
			surface.MountName = MountName;
		}

		if ( surface.Active ) surface.Reopen();
		surface.WorldTransform = new Transform( position, rotation );
		surface.GameObject.Enabled = true;
		var other = orange ? _blue : _orange;
		if ( other.IsValid() && other.Active ) other.Disturb();
		else if ( orange ? !CanFireBlue : !CanFireOrange )
			MapPortal.LinkPartner( surface );
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( $"{effects}_success", Impact( position, rotation ), MountName );
		if ( Sounds.Sound( $"Portal.open_{color}", MountName ) is { } open ) Sound.Play( open, position );
	}

	SceneTrace Trace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to )
		.IgnoreGameObjectHierarchy( AimIgnoreRoot )
		.WithoutTags( "trigger", "player", "playercontroller", PortalSurface.Tag );

	/// <summary>
	/// Only the static world takes portals: not props (static ones included), movers, glass, water, sky,
	/// or brush sides with %noportal materials.
	/// </summary>
	bool Portalable( in SceneTraceResult hit ) =>
		hit.Body is { IsValid: true, BodyType: PhysicsBodyType.Static }
		&& !hit.HasTag( "source1_window" ) && !hit.HasTag( "source1_sky" ) && !hit.HasTag( "source1_water" )
		&& !hit.StartedSolid
		&& !IsStudioModel( hit.GameObject )
		&& !(hit.Surface?.ResourceName?.Contains( "glass", StringComparison.OrdinalIgnoreCase ) ?? false)
		&& PortalSurfaceFlags.At( Scene, hit.HitPosition, hit.Normal ) == 0;

	/// <summary>Portal never puts portals on models, which includes the map's static props.</summary>
	static bool IsStudioModel( GameObject go ) =>
		go.IsValid() && go.GetComponent<ModelRenderer>()?.Model?.ResourcePath is { } path && path.Contains( ".mdl", StringComparison.OrdinalIgnoreCase );

	/// <summary>The other open portals, every one but the portal this shot replaces.</summary>
	PortalPlacement Placement( bool orange )
	{
		var replacing = orange ? _orange : _blue;
		var others = Scene.GetAllComponents<PortalSurface>()
			.Where( p => p.Active && p != replacing )
			.Select( p => p.WorldTransform )
			.ToList();
		return new PortalPlacement( Scene, Trace, others );
	}
}
