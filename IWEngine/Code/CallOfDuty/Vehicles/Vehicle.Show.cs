using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

// What everyone sees and hears of it
public sealed partial class Vehicle
{
	const string BlastEffect = "fx/explosions/vehicles/t34_mp_n/1st_exp_v2.efx", BurnEffect = "fx/explosions/vehicles/t34_mp_n/burn_smoke.efx", SecondBlast = "fx/explosions/vehicles/t34_mp_n/2nd_exp.efx";
	const string SmokeEffect = "fx/map_mp/mp_smoke_vehicle_damage.efx", BumpEffect = "fx/vehicle/vehicle_collision.efx", FireSound = "distantfire";
	const float Recoil = 14, RecoilTime = 0.9f, MostRolled = 60, SecondBlastDelay = 2.5f;

	(float Turret, float Pitch, float TopYaw, float TopPitch) _seen;
	float _steered, _wasTurret;
	string _shownModel;
	VehicleRig _shownRig;
	TimeSince _sinceShot = 10, _sinceTurned = 10;
	bool _burst;
	TimeSince _sinceBurst;
	TimeUntil _nextSmoke = 0;
	SoundHandle _idle, _engine, _turret, _burning;
	float _idleVolume, _engineVolume;
	readonly FireLoop _sideLoop = new();

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Kind is not { } kind || Mount is not { } mount ) return;
		var wanted = IsWreck ? kind.Wreck : ModelName;
		if ( wanted != _shownModel ) _ = Show( mount, wanted );
		float delta = Time.Delta, soon = MathF.Min( 1, delta * 14 );
		_seen.Turret += MathX.DeltaDegrees( _seen.Turret, TurretYaw ) * soon;
		_seen.TopYaw += MathX.DeltaDegrees( _seen.TopYaw, TopYaw ) * soon;
		_seen.Pitch = _seen.Pitch.LerpTo( GunPitch, soon );
		_seen.TopPitch = _seen.TopPitch.LerpTo( TopPitch, soon );
		Follow();
		_steered = _steered.LerpTo( Steer, soon );
		Roll();
		if ( _burst != IsWreck ) Burn( mount );
		if ( IsWreck )
		{
			Quiet();
			return;
		}
		Sound( mount, kind );
		if ( Health < MaxHealth * SmokeShare && !kind.IsFixed && _nextSmoke )
		{
			_nextSmoke = 0.4f;
			Effects.PlayOn( Scene, SmokeEffect, () => this.IsValid() && !IsWreck ? new Transform( WorldTransform.PointToWorld( new Vector3( Kind.IsTank ? -70 : 50, 0, 45 ) ), Rotation.LookAt( Vector3.Up ) ) : null );
		}
	}

	async Task Show( GameMount mount, string model )
	{
		_shownModel = model;
		if ( mount.FindModel( model ) is not { } path || await PreparedModel.LoadAsync( path ) is not { IsValid: true, IsError: false } made || !this.IsValid() || _shownModel != model || !Renderer.IsValid() ) return;
		// Bones that were put somewhere stay there, and what's left has its own
		if ( Renderer.Enabled ) Renderer.ClearPhysicsBones();
		Renderer.Model = made;
		Renderer.Enabled = true;
		_shownRig = IsWreck ? null : Kind?.RigOf( mount, model );
		StartRolling( mount, path );
		foreach ( var gun in new[] { Kind?.MainGun, Kind?.SideGun, Kind?.TopGun } ) if ( gun is not null ) mount.Pictures?.Prepare( gun.WorldFlash );
		if ( Kind is { IsMounted: true } )
		{
			mount.Pictures?.Prepare( Kind.TopGun.ViewFlash );
			return;
		}
		foreach ( var effect in new[] { BlastEffect, BurnEffect, SecondBlast, SmokeEffect, BumpEffect, mount.ImpactOf( "tank_explode", "default" ) } ) mount.Pictures?.Prepare( effect );
	}

	protected override void OnPreRender()
	{
		if ( IsWreck || _shownRig is not { } rig || !Renderer.IsValid() || !Renderer.Enabled || Kind is not { } kind ) return;
		PoseGuns( rig, _seen.Turret, _seen.Pitch, _seen.TopYaw, _seen.TopPitch );
		if ( kind.MainGun is not null && _sinceShot < RecoilTime )
		{
			float back = _sinceShot < 0.08f ? _sinceShot / 0.08f : 1 - (_sinceShot - 0.08f) / (RecoilTime - 0.08f);
			int barrel = rig.NumberOf( "barrel_recoil" ) is >= 0 and var own ? own : rig.NumberOf( "recoil" );
			if ( barrel >= 0 ) _moves[barrel] = (rig.MainAim.ToRotation().Backward * Recoil * back, Rotation.Identity);
		}
		if ( kind.File.Steers )
			foreach ( var bone in new[] { "tag_wheel_front_left", "tag_wheel_front_right" } )
				if ( rig.NumberOf( bone ) is >= 0 and var number ) _moves[number] = (Vector3.Zero, Rotation.FromYaw( _steered * 28 ));
		if ( rig.NumberOf( "tag_steering_wheel" ) is >= 0 and var wheel ) _moves[wheel] = (Vector3.Zero, Rotation.FromAxis( (rig.PlaceOf( "tag_steeringwheel" ) - rig.PlaceOf( "tag_steering_wheel" )).Normal, _steered * 70 ));
		rig.Pose( _moves, _pose );
		var bones = Renderer.Model.Bones.AllBones;
		for ( int i = 0; i < _pose.Length && i < bones.Count; i++ ) Renderer.SetBoneTransform( bones[i], _pose[i] );
		ShowRolling( rig, bones );
		PlaceSeats( rig, kind );
	}

	/// <summary>Those on a turret turn along with it.</summary>
	void PlaceSeats( VehicleRig rig, VehicleKind kind )
	{
		if ( kind.IsMounted )
		{
			if ( Seats.FirstOrDefault() is { IsValid: true } post ) PlaceGunner( rig, post );
			return;
		}
		foreach ( var seat in Seats )
		{
			if ( !seat.IsValid() || kind.Seats.ElementAtOrDefault( seat.Number ).Bone is not { } bone || rig.NumberOf( bone ) is not (>= 0 and var number) ) continue;
			var (at, facing) = (_pose[number], _pose[number].Rotation.Yaw() - rig.RestOf( bone ).Rotation.Yaw());
			// On tanks it hangs from the turret, but whoever has the gun goes round with that
			if ( seat.Kind == SeatKind.Gunner && rig.NumberOf( "tag_secondary_base" ) is >= 0 and var mount )
			{
				facing = _pose[mount].Rotation.Yaw() - rig.RestOf( "tag_secondary_base" ).Rotation.Yaw();
				at.Position = _pose[mount].Position + Rotation.FromYaw( facing ) * (rig.PlaceOf( bone ) - rig.PlaceOf( "tag_secondary_base" ));
			}
			seat.LocalTransform = new Transform( at.Position + Vector3.Down * kind.DropOf( seat.Kind, rig ), Rotation.FromYaw( facing ) );
		}
	}

	/// <summary>Where someone in it looks at first.</summary>
	internal float FacingOf( VehicleSeat seat ) => WorldRotation.Yaw() + (Rig is not { } rig ? 0 : seat.Kind switch
	{
		SeatKind.Driver when Kind.MainGun is not null => rig.MainAim.yaw + TurretYaw,
		SeatKind.Gunner => rig.TopAim.yaw + TopYaw + (Kind.MainGun is null ? 0 : TurretYaw),
		_ => 0
	});

	/// <summary>Where the eyes of someone in it are.</summary>
	internal Vector3 EyesOf( VehicleSeat seat )
	{
		if ( (_shownRig ?? Rig) is not { } rig || _pose.Length != rig.Count ) return seat.WorldPosition + Vector3.Up * 32;
		var bone = seat.Kind switch { SeatKind.Driver => "tag_aimdownbarrel", SeatKind.Gunner => "tag_secondary_view", _ => null };
		if ( bone is not null && rig.Has( bone ) ) return PlaceOf( rig, bone ).Position;
		if ( seat.Kind == SeatKind.Gunner && rig.Has( "tag_secondary_gun" ) ) return PlaceOf( rig, "tag_secondary_gun" ).PointToWorld( new Vector3( -18, 0, 7 ) );
		return seat.WorldPosition + Vector3.Up * (Kind.IsFixed ? 60 : 32);
	}

	/// <summary>Someone with all that they sit in.</summary>
	internal static GameObject WholeOf( GameObject person ) => SeatOf( person )?.Vehicle?.GameObject ?? person;

	/// <summary>How someone sits there, or null when they just stand.</summary>
	internal static Pose? PoseIn( VehicleSeat seat )
	{
		if ( !seat.IsValid() || seat.Vehicle is not { Kind: { } kind } vehicle ) return null;
		if ( kind.IsMounted )
		{
			bool shoots = vehicle._sinceTopShown < 0.16f;
			return kind.Post == Stance.Prone ? shoots ? Pose.LyingGunnerFire : Pose.LyingGunner : shoots ? Pose.StandingGunnerFire : Pose.StandingGunner;
		}
		if ( kind.IsFixed ) return null;
		return seat.Kind switch
		{
			SeatKind.Gunner => vehicle._sinceTopShown < 0.16f ? Pose.GunnerFire : Pose.Gunner,
			SeatKind.Passenger => Pose.Ride,
			_ => vehicle.Steer > 0.35f ? Pose.DriveLeft : vehicle.Steer < -0.35f ? Pose.DriveRight : MathF.Abs( vehicle.Speed ) > 40 ? Pose.Drive : Pose.Sit
		};
	}

	/// <summary>Whether nobody can see who sits there.</summary>
	internal static bool Hides( VehicleSeat seat ) => seat.IsValid() && seat.Vehicle?.Kind is { } kind && !kind.IsOpen( seat.Kind );
	TimeSince _sinceTopShown = 10;

	// The camera of whoever sits in it on this computer

	/// <summary>Look through the sight, or through the eyes, instead of from behind.</summary>
	internal bool LooksOut { get; set; }

	int ICameraModifier.CameraOrder => 100;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( IsWreck || camera != Scene.Camera || VehicleSystem.Mine is not { } seat || seat.Vehicle != this || seat.GetOccupant() is not { } player || Kind is not { } kind ) return;
		var way = player.EyeAngles.ToRotation();
		view.Rotation = way;
		if ( seat.Kind == SeatKind.Gunner || LooksOut )
		{
			view.Position = EyesOf( seat );
			// The game's guns that stand on something are seen like this
			if ( kind.IsMounted ) LookOver( player, ref view );
			else if ( seat.Kind != SeatKind.Passenger && !(seat.Kind == SeatKind.Driver && kind.MainGun is null) ) view.FieldOfView = MathF.Min( view.FieldOfView, 62 );
			view.ZNear = MathF.Min( view.ZNear, 2 );
			return;
		}
		var around = WorldTransform.PointToWorld( new Vector3( 0, 0, kind.IsTank ? 150 : kind.IsFixed ? 125 : 95 ) );
		float far = kind.IsTank ? 270 : kind.IsFixed ? 220 : 200;
		var hit = Scene.Trace.Ray( around, around - way.Forward * far ).Radius( 8 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithoutTags( "trigger", "player", "npc", "playercontroller", MapFiller.ClipTag, "projectile", Tag ).Run();
		view.Position = hit.EndPosition;
		// The one who drives can be seen from here
		camera.RenderExcludeTags.Remove( "viewer" );
	}

	/// <summary>Where the shots of whoever sits there would go.</summary>
	internal Vector3? AimOf( SeatKind seat )
	{
		if ( _shownRig is not { } rig || _pose.Length != rig.Count || (seat == SeatKind.Gunner ? Kind.TopGun : Kind.MainGun) is null ) return null;
		var barrel = PlaceOf( rig, seat == SeatKind.Gunner ? "tag_secondary_flash" : "tag_flash" );
		return Scene.Trace.Ray( barrel.Position, barrel.Position + barrel.Rotation.Forward * BulletReach ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playercontroller", MapFiller.ClipTag, "projectile" ).Run().EndPosition;
	}

	// Noise

	void Sound( GameMount mount, VehicleKind kind )
	{
		bool runs = !kind.IsFixed && Driver.IsValid();
		float share = Math.Clamp( MathF.Max( MathF.Abs( Speed ) / MathF.Max( 1, kind.File.TopSpeed ), MathF.Abs( _turning ) / MathF.Max( 1, kind.File.TurnRate ) * 0.5f ), 0, 1 );
		if ( runs )
		{
			if ( _idle is not { IsValid: true, IsStopped: false } && (_idle = mount.Sounds?.Play( kind.File.Idle, GameObject, Vector3.Up * 40 )) is { } idle ) _idleVolume = idle.Volume;
			if ( _engine is not { IsValid: true, IsStopped: false } && (_engine = mount.Sounds?.Play( kind.File.Engine, GameObject, Vector3.Up * 40 )) is { } engine ) _engineVolume = engine.Volume;
			if ( _idle is { IsValid: true } ) (_idle.Volume, _idle.Pitch) = (_idleVolume * (1 - share * 0.8f), 1 + share * 0.15f);
			if ( _engine is { IsValid: true } ) (_engine.Volume, _engine.Pitch) = (_engineVolume * MathF.Min( 1, share * 1.6f ), 0.8f + share * 0.35f);
		}
		else
		{
			_idle?.Stop( 0.4f );
			_engine?.Stop( 0.4f );
			(_idle, _engine) = (null, null);
		}
		if ( MathF.Abs( MathX.DeltaDegrees( _wasTurret, TurretYaw ) ) > 0.05f ) _sinceTurned = 0;
		_wasTurret = TurretYaw;
		bool makes = kind.IsTank || kind.IsFixed ? _sinceTurned < 0.15f && Driver.IsValid() : Horn;
		if ( makes && _turret is not { IsValid: true, IsStopped: false } ) _turret = mount.Sounds?.Play( kind.File.TurretSound, GameObject, Vector3.Up * 80 );
		else if ( !makes && _turret is not null )
		{
			_turret.Stop( 0.05f );
			_turret = null;
			mount.Sounds?.Play( kind.File.TurretStop, GameObject, Vector3.Up * 80 );
		}
		_sideLoop.Tend( mount.Sounds );
	}

	void Quiet()
	{
		foreach ( var sound in new[] { _idle, _engine, _turret } ) sound?.Stop( 0.1f );
		(_idle, _engine, _turret) = (null, null, null);
		_sideLoop.End();
	}

	protected override void OnDisabled()
	{
		Quiet();
		_burning?.Stop();
	}

	void Burn( GameMount mount )
	{
		if ( _burning is null )
		{
			_sinceBurst = 0;
			_burning = mount.Sounds?.Play( FireSound, GameObject, Vector3.Up * 50 );
			Effects.PlayOn( Scene, BurnEffect, () => this.IsValid() ? new Transform( WorldPosition + Vector3.Up * 40, Rotation.LookAt( Vector3.Up ) ) : null );
		}
		if ( _sinceBurst < SecondBlastDelay ) return;
		_burst = true;
		Effects.Play( Scene, SecondBlast, WorldPosition + Vector3.Up * 40 );
	}

	// Things that happen once

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBlast()
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		Effects.Play( Scene, BlastEffect, WorldPosition + Vector3.Up * 40 );
		if ( mount.Sounds.FirstOf( "explo_metal_rand", "tank_explode_metal", "tank_explode_default" ) is { } sound ) mount.Sounds.PlayAt( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowStart()
	{
		if ( Kind is { File.Steers: true } ) Mount?.Sounds?.Play( "jeep_start", GameObject, Vector3.Up * 40 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBump( Vector3 at, float volume )
	{
		if ( Mount?.Sounds?.PlayAt( Kind?.File.Impact, at ) is { } sound ) sound.Volume *= volume;
		Effects.Play( Scene, BumpEffect, at );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowHitPerson( Vector3 at ) => Mount?.Sounds?.PlayAt( "vehicle_hit_person", at );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowMain()
	{
		if ( Application.IsDedicatedServer || Kind is not { MainGun: { } gun } kind || Mount is not { } mount ) return;
		_sinceShot = 0;
		mount.Sounds.Play( gun["fireSound"], GameObject, Vector3.Up * 90 );
		Effects.PlayOn( Scene, gun.WorldFlash, () => this.IsValid() && _shownRig is { } rig && _pose.Length == rig.Count ? PlaceOf( rig, "tag_flash" ) : null );
		_ = Reload( mount, kind.IsFixed ? "flak_reload" : "tank_reload" );
	}

	async Task Reload( GameMount mount, string sound )
	{
		await Task.DelaySeconds( ReloadSoundDelay );
		if ( this.IsValid() && !IsWreck ) mount.Sounds?.Play( sound, GameObject, Vector3.Up * 80 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowBullet( bool top, Vector3 to, Vector3 normal, GameObject target, bool lands )
	{
		if ( Application.IsDedicatedServer || (top ? Kind?.TopGun : Kind?.SideGun) is not { } gun || Mount is not { } mount || _shownRig is not { } rig || _pose.Length != rig.Count ) return;
		var bone = top ? "tag_secondary_flash" : rig.Has( "tag_coaxel" ) ? "tag_coaxel" : "tag_altfire";
		mount.Sounds.Play( gun["fireSound"], GameObject, Vector3.Up * 90 );
		_sideLoop.Shoot( mount.Sounds, gun, GameObject );
		var from = PlaceOf( rig, bone );
		bool mine = Kind.IsMounted && VehicleSystem.Mine?.Vehicle == this;
		Effects.PlayOn( Scene, mine ? gun.ViewFlash ?? gun.WorldFlash : gun.WorldFlash, () => this.IsValid() && _shownRig is not null ? PlaceOf( _shownRig, bone ) : null );
		Effects.Shoot( Scene, GunHit.Tracer, from.Position, to );
		GunHit.Whizz( Scene, null, from.Position, to );
		if ( lands ) GunHit.Land( target, null, to, normal, (to - from.Position).Normal, true );
		if ( top ) _sinceTopShown = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowOverheat( Vector3 at ) => Mount?.Sounds?.PlayAt( "mg_overheat_vehicle", at );
}
