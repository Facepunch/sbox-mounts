using System;
using Result = Source1.Portals.PortalPlacement.Result;

namespace Source1.Portals;

/// <summary>
/// weapon_portalgun: primary fire places the blue portal and secondary fire the orange one on the static surface
/// it's aimed at, fitted onto the surface the way Portal nudges a shot that overlaps an edge. Reload fizzles both.
/// </summary>
[Title( "Portal Gun" )]
[Category( "Portal" )]
public sealed partial class PortalGun : Weapon, PlayerController.IEvents
{
	public PortalGun()
	{
		AttackDamageTags = [];
	}

	const float Range = 56755.84f;
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => [("fizzle", false)];

	const string MountName = "portal";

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

	[ConVar( "portal_scale", ConVarFlags.Server | ConVarFlags.Replicated, Min = 1, Max = PortalSize.MaxScale,
		Help = "Opening size multiplier for new Portal Gun pairs. Reload to close an existing pair before changing size." )]
	public static int PortalScale { get; set; } = 1;

	[Sync( SyncFlags.FromHost )] public int PairScale { get; private set; } = 1;
	PortalSize OpeningSize => new( PairScale );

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

	Component PlayerController.IEvents.GetUsableComponent( GameObject hit )
	{
		if ( !IsHeld || !HasOwner || hit.Tags.Has( "trigger" ) ) return null;
		return ChamberCarry.FindThroughPortal( Owner, out _ );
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
	void Shoot( bool orange ) => Shoot( orange, AimRay );

	internal void Shoot( bool orange, Ray aim )
	{
		if ( !Networking.IsHost || !(orange ? CanFireOrange : CanFireBlue) ) return;
		// Keep both shots at the same size, including replacements. Guns
		// paired with a fixed map portal must match its authored opening.
		if ( !BluePlaced && !OrangePlaced )
		{
			var scale = CanFireOrange && CanFireBlue ? Math.Clamp( PortalScale, 1, PortalSize.MaxScale ) : 1;
			if ( scale != PairScale )
			{
				_blueShot++;
				_orangeShot++;
				PairScale = scale;
			}
		}
		if ( HasOwner && !Owner.ThirdPerson ) aim = PortalSurface.PlayerAim( Owner, aim );
		if ( PortalPlacement.NearPortal( Scene, aim ) is { } near )
		{
			_ = Fire( orange, aim, near.WorldPosition, near.WorldPosition, near.WorldRotation, Result.Near, near.Linked );
			return;
		}
		var end = aim.Position + aim.Forward * Range;
		var hit = TraceShot( aim, end );
		// Portal's shot carries on through pass-through surfaces (the orange light strips).
		for ( var i = 0; i < 4 && hit.Hit && (PortalSurfaceFlags.At( hit ) & PortalSurfaceFlags.PassThrough) != 0; i++ )
			hit = TraceShot( new Ray( hit.HitPosition + aim.Forward * 2, aim.Forward ), end );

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
		if ( hit.Hit ) rotation = PortalVolume.Orient( Scene, position, rotation, OpeningSize, orange ? _blue : _orange );
		var step = Owner?.Mode is Sandbox.Movement.MoveModeWalk walk ? walk.StepUpHeight : 0;
		var result = hit.Hit && Portalable( hit )
			? Placement( orange ).Verify( ref position, rotation, h => Portalable( h ), step )
			: Result.BadSurface;
		_ = Fire( orange, aim, shotEnd, result == Result.Success ? position : shotEnd, rotation, result );
	}

	async Task Fire( bool orange, Ray aim, Vector3 hit, Vector3 end, Rotation rotation, Result result, PortalSurface exit = null )
	{
		// Time the shot to the trace, even when placement nudges the endpoint.
		var basis = Rotation.LookAt( aim.Forward );
		var start = HasOwner ? aim.Position + basis.Forward * 30 + basis.Right * 4 - basis.Up * 5 : aim.Position;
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
		if ( result != Result.BadSurface )
		{
			var placement = Placement( orange );
			result = placement.CheckArrival( end, rotation, result );
			if ( result == Result.Success && (!Portalable( SupportAt( end, rotation ) )
				|| !placement.HasBacking( end, rotation, h => Portalable( h ) )) ) result = Result.BadSurface;
		}
		if ( result != Result.Success )
		{
			FailedPlacement( orange, end, rotation, (byte)result );
			return;
		}

		Place( orange, end, rotation );
		foreach ( var portal in Scene.GetAllComponents<MapPortal>() )
			if ( portal.Gun == this && portal.Orange == orange ) portal.Placed( AimIgnoreRoot );
	}

	internal void InheritPortals( PortalGun source )
	{
		PairScale = source.PairScale;
		if ( source.BluePlaced ) Place( false, source.BluePosition, source.BlueRotation );
		if ( source.OrangePlaced ) Place( true, source.OrangePosition, source.OrangeRotation );
	}

	void Place( bool orange, Vector3 end, Rotation rotation )
	{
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

		// The shot can land between physics steps. A crossing on the next
		// step must use the new destination even before the next render.
		if ( Active ) UpdatePortals();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Fizzle() => FizzleFromCleanser();

	/// <summary>Fizzle both portals when the player enters a cleanser. Host only.</summary>
	public bool FizzleFromCleanser()
	{
		if ( !Networking.IsHost ) return false;
		var fizzled = FizzlePortal( false );
		fizzled |= FizzlePortal( true );
		if ( fizzled ) FizzleEffects();
		return fizzled;
	}

	internal bool FizzlePortal( bool orange )
	{
		if ( orange )
		{
			_orangeShot++;
			if ( !OrangePlaced ) return false;
			OrangePlaced = false;
			OrangeSerial++;
		}
		else
		{
			_blueShot++;
			if ( !BluePlaced ) return false;
			BluePlaced = false;
			BlueSerial++;
		}
		UpdatePortals();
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
		UpdatePortals();
	}

	void UpdatePortals()
	{
		var bluePlaced = UpdatePortal( ref _blue, ref _blueSeen, false, BluePlaced, BluePosition, BlueRotation, BlueSerial );
		var orangePlaced = UpdatePortal( ref _orange, ref _orangeSeen, true, OrangePlaced, OrangePosition, OrangeRotation, OrangeSerial );
		if ( _blue.IsValid() && _blue.Active && _orange.IsValid() && _orange.Active )
			_blue.Link( _orange );
		if ( bluePlaced || orangePlaced ) PortalVolume.OnPortalPlaced( bluePlaced ? _blue : _orange );
	}

	/// <summary>Builds this client's copy of a portal from the host's placement, with its open and close effects.</summary>
	bool UpdatePortal( ref PortalSurface surface, ref int seen, bool orange, bool placed, Vector3 position, Rotation rotation, int serial )
	{
		if ( seen == serial && (surface.IsValid() && surface.Active) == placed
			&& (!placed || surface.Size == OpeningSize) ) return false;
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
			return false;
		}

		if ( !surface.IsValid() )
		{
			var go = new GameObject( false, orange ? "Orange portal" : "Blue portal" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.NetworkMode = NetworkMode.Never;
			surface = go.AddComponent<PortalSurface>();
			surface.IsSecondary = orange;
			surface.Fizzle = () => FizzlePortal( orange );
		}

		if ( surface.Active && surface.Size != OpeningSize ) surface.GameObject.Enabled = false;
		if ( surface.Active ) surface.Reopen();
		surface.Size = OpeningSize;
		surface.WorldTransform = new Transform( position, rotation );
		var supports = PortalPlacement.Supports( position, rotation, TraceBrush, OpeningSize );
		surface.SetSupports( supports.Where( h => IsPanel( h ) ).Select( h => h.Body ) );
		surface.GameObject.Enabled = true;
		var other = orange ? _blue : _orange;
		if ( other.IsValid() && other.Active ) other.Disturb();
		else if ( orange ? !CanFireBlue : !CanFireOrange )
			MapPortal.LinkPartner( surface );
		if ( Application.IsDedicatedServer ) return true;
		MountedEffects.Spawn( $"{effects}_success", Impact( position, rotation ), MountName );
		if ( Sounds.Sound( $"Portal.open_{color}", MountName ) is { } open ) Sound.Play( open, position );
		return true;
	}

	// The trace already skips triggers and dynamic bodies (including players).
	// Shots go through grates, but the fit has to clear their solid edges.
	SceneTrace TraceGeometry( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreDynamic()
		.IgnoreGameObjectHierarchy( AimIgnoreRoot )
		.WithoutTags( "playerclip", PortalSurface.FrameTag, PortalSurface.ShadowTag,
			ActivatorFilter.ClassTag + "npc_security_camera", ActivatorFilter.ClassTag + "prop_physics", ActivatorFilter.ClassTag + "func_physbox" );

	SceneTrace Trace( Vector3 from, Vector3 to ) => TraceGeometry( from, to ).WithoutTags( "source1_grate" );

	// A long ray can miss both hulls at a shared edge. If a narrow sweep
	// found a closer surface, retrace the original line just past contact.
	// The sweep's normal can point into the seam instead of out of the wall.
	SceneTraceResult TraceShot( Ray aim, Vector3 end )
	{
		var trace = Trace( aim.Position, end );
		var ray = trace.Run();
		var contact = trace.Radius( 0.025f ).Run();
		if ( !contact.Hit || contact.StartedSolid || (ray.Hit && ray.Distance <= contact.Distance + 0.25f) ) return ray;

		var face = Trace( aim.Position, aim.Position + aim.Forward * (contact.Distance + 1) ).Run();
		return face.Hit && !face.StartedSolid && face.Normal.Dot( contact.Normal ) > 0.999f ? face : contact;
	}

	SceneTrace TraceBrush( Vector3 from, Vector3 to ) =>
		TraceGeometry( from, to ).WithoutTags( ActivatorFilter.ClassTag + "prop_static" );

	SceneTraceResult SupportAt( Vector3 position, Rotation rotation ) =>
		Trace( position + rotation.Forward, position - rotation.Forward ).Run();

	static bool IsPanel( in SceneTraceResult hit ) => hit.HasTag( ActivatorFilter.ClassTag + "func_brush" );

	// A stationary brush panel can support a portal between movements.
	// Keyframed doors, props and moving surfaces still block the shot.
	bool Portalable( in SceneTraceResult hit ) =>
		hit.Hit && hit.Body is { IsValid: true } body
		&& (body.BodyType == PhysicsBodyType.Static || (body.BodyType == PhysicsBodyType.Keyframed
			&& IsPanel( hit ) && body.Velocity.IsNearZeroLength && body.AngularVelocity.IsNearZeroLength))
		&& !hit.HasTag( "source1_grate" ) && !hit.HasTag( "source1_window" ) && !hit.HasTag( "source1_sky" ) && !hit.HasTag( "source1_water" )
		&& !hit.StartedSolid
		&& !hit.HasTag( ActivatorFilter.ClassTag + "prop_static" ) && !IsStudioModel( hit.GameObject )
		&& !(hit.Surface?.ResourceName?.Contains( "glass", StringComparison.OrdinalIgnoreCase ) ?? false)
		&& PortalSurfaceFlags.At( hit ) == 0;

	/// <summary>Portal never puts portals on models, which includes the map's static props.</summary>
	static bool IsStudioModel( GameObject go ) =>
		go.IsValid() && go.GetComponent<ModelRenderer>()?.Model?.ResourcePath is { } path && path.Contains( ".mdl", StringComparison.OrdinalIgnoreCase );

	/// <summary>The other open portals, every one but the portal this shot replaces.</summary>
	PortalPlacement Placement( bool orange )
	{
		var replacing = orange ? _orange : _blue;
		var others = Scene.GetAllComponents<PortalSurface>()
			.Where( p => p.Active && p != replacing )
			.Select( p => (p.WorldTransform, p.Size) )
			.ToList();
		// The impact and final center must be exposed, but the corner and
		// floor probes fit to the brush behind decorative trim.
		return new PortalPlacement( Scene, TraceBrush, others, OpeningSize );
	}
}
