using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

// Its guns, on the host
public sealed partial class Vehicle
{
	const float BulletReach = 10000, BulletSpread = 0.35f, CoolAfter = 0.3f, CoolRate = 20, ReadyHeat = 0.35f, ReloadSoundDelay = 0.5f;

	/// <summary>How far everything is turned from where it points at rest, in degrees.</summary>
	[Sync( SyncFlags.FromHost )] float TurretYaw { get; set; }
	[Sync( SyncFlags.FromHost )] float GunPitch { get; set; }
	[Sync( SyncFlags.FromHost )] float TopYaw { get; set; }
	[Sync( SyncFlags.FromHost )] float TopPitch { get; set; }
	/// <summary>When the big gun can shoot again.</summary>
	[Sync( SyncFlags.FromHost )] TimeUntil Loaded { get; set; } = 0;
	/// <summary>How hot the machine guns are, up to 1. Then they have to cool down.</summary>
	[Sync( SyncFlags.FromHost )] float SideHeat { get; set; }
	[Sync( SyncFlags.FromHost )] float TopHeat { get; set; }
	[Sync( SyncFlags.FromHost )] bool Horn { get; set; }

	TimeUntil _nextSide = 0, _nextTop = 0;
	TimeSince _sinceSide = 10, _sinceTop = 10;
	bool _sideStuck, _topStuck;
	Transform[] _pose = [];
	readonly Dictionary<int, (Vector3, Rotation)> _moves = [];

	/// <summary>Where all bones are, from its own place.</summary>
	void PoseGuns( VehicleRig rig, float turret, float pitch, float topYaw, float topPitch )
	{
		_moves.Clear();
		void turn( string bone, Rotation by )
		{
			if ( rig.NumberOf( bone ) is >= 0 and var number ) _moves[number] = (Vector3.Zero, by);
		}
		// Up and down around how the gun points at rest, which isn't always straight ahead
		static Rotation tilt( float rest, float by ) => Rotation.FromYaw( rest ) * Rotation.FromPitch( by ) * Rotation.FromYaw( -rest );
		if ( Kind.MainGun is not null )
		{
			turn( "tag_turret", Rotation.FromYaw( turret ) );
			turn( "tag_barrel", tilt( rig.MainAim.yaw, pitch ) );
		}
		if ( Kind.IsMounted )
		{
			// The gun itself, and the places around it
			var by = Rotation.FromYaw( topYaw ) * Rotation.FromPitch( topPitch );
			turn( "mg01", by );
			turn( "tag_aim", by );
		}
		else if ( Kind.TopGun is not null )
		{
			turn( "tag_secondary_base", Rotation.FromYaw( topYaw ) );
			turn( "tag_secondary_gun", tilt( rig.TopAim.yaw, topPitch ) );
		}
		if ( _pose.Length != rig.Count ) _pose = new Transform[rig.Count];
	}

	Transform PlaceOf( VehicleRig rig, string bone ) => rig.NumberOf( bone ) is >= 0 and var number && number < _pose.Length ? WorldTransform.ToWorld( _pose[number] ).WithScale( 1 ) : WorldTransform;

	/// <summary>Where the main gun really points.</summary>
	(Vector3 From, Vector3 Way) MainRay( VehicleRig rig )
	{
		var barrel = PlaceOf( rig, "tag_flash" );
		return (barrel.Position, barrel.Rotation.Forward);
	}

	void Shoot( VehicleKind kind )
	{
		if ( Rig is not { } rig ) return;
		var (driver, gunner) = (OrderOf( SeatKind.Driver ), OrderOf( SeatKind.Gunner ));
		if ( kind.MainGun is not null && driver.Age < 0.5f && Driver.IsValid() ) AimMain( kind, rig, driver.Point );
		if ( kind.TopGun is not null && gunner.Age < 0.5f && PersonIn( SeatKind.Gunner ).IsValid() ) AimTop( kind, rig, gunner.Point );
		PoseGuns( rig, TurretYaw, GunPitch, TopYaw, TopPitch );
		rig.Pose( _moves, _pose );
		// Everyone else does that when they draw it
		if ( Application.IsDedicatedServer ) PlaceSeats( rig, kind );
		Horn = !kind.IsTank && !kind.IsFixed && driver.FiresOther && Driver.IsValid();

		if ( kind.MainGun is { } main && driver.Fires && Loaded )
		{
			Loaded = main.FireTime;
			var (from, way) = MainRay( rig );
			VehicleShell.Launch( this, main, Driver, MainGun.GameObject, from, way );
			ShowMain();
			EnemySoldier.Hear( Scene, Driver, WorldPosition );
		}
		if ( kind.SideGun is { } side ) (SideHeat, _sideStuck) = Tend( side, SideGun, rig.Has( "tag_coaxel" ) ? "tag_coaxel" : "tag_altfire", driver.FiresOther, Driver, SideHeat, _sideStuck, ref _nextSide, ref _sinceSide );
		if ( kind.TopGun is { } top ) (TopHeat, _topStuck) = Tend( top, TopGun, "tag_secondary_flash", gunner.Fires, PersonIn( SeatKind.Gunner ), TopHeat, _topStuck, ref _nextTop, ref _sinceTop );

		(float, bool) Tend( WeaponFile gun, VehicleGun source, string muzzle, bool fires, GameObject shooter, float heat, bool stuck, ref TimeUntil next, ref TimeSince since )
		{
			if ( since > CoolAfter || stuck ) heat = MathF.Max( 0, heat - gun.Number( "cooldownRate", 0.01f ) * CoolRate * Time.Delta );
			if ( stuck && heat < ReadyHeat ) stuck = false;
			if ( !fires || stuck || !next || !shooter.IsValid() ) return (heat, stuck);
			(next, since) = (gun.FireTime, 0);
			// Before the expansion, those in maps never got hot
			heat += gun.Number( "fireHeat", kind.IsMounted ? 0 : 0.04f );
			var place = PlaceOf( rig, muzzle );
			ShootBullet( gun, source, shooter, place.Position, place.Rotation.Forward );
			if ( heat < 1 ) return (heat, false);
			ShowOverheat( place.Position );
			return (1, true);
		}
	}

	void AimMain( VehicleKind kind, VehicleRig rig, Vector3 point )
	{
		var (file, turn) = (kind.File, Rotation.FromYaw( TurretYaw ));
		var (middle, barrel) = (rig.PlaceOf( "tag_turret" ), rig.PlaceOf( "tag_barrel" ));
		// The barrel isn't in the middle of the turret, so this gets there step by step
		var way = Rotation.LookAt( WorldTransform.PointToLocal( point ) - (middle + turn * (barrel - middle)) ).Angles();
		float step = file.TurretRate * Time.Delta;
		if ( file.TurretLeft > 0 || file.TurretRight > 0 ) TurretYaw = Turn( TurretYaw, way.yaw - rig.MainAim.yaw, step, file.TurretLeft, file.TurretRight );
		GunPitch = GunPitch.Approach( Math.Clamp( MathX.DeltaDegrees( rig.MainAim.pitch, way.pitch ), -file.TurretUp, file.TurretDown ), step );
	}

	void AimTop( VehicleKind kind, VehicleRig rig, Vector3 point )
	{
		bool turns = kind.MainGun is not null;
		var (middle, gun, turret) = (rig.PlaceOf( "tag_turret" ), rig.PlaceOf( "tag_secondary_gun" ), Rotation.FromYaw( turns ? TurretYaw : 0 ));
		var local = turret.Inverse * (WorldTransform.PointToLocal( point ) - middle) + middle;
		var way = Rotation.LookAt( local - gun ).Angles();
		// Players have these in their own hands
		float step = (!kind.IsMounted ? kind.File.TopRate : PersonIn( SeatKind.Gunner )?.GetComponent<EnemySoldier>().IsValid() == true ? kind.TopGun.Number( "horTurnSpeed", 40 ) * 2 : 1000) * Time.Delta;
		var (left, right, up, down) = Reach;
		TopYaw = Turn( TopYaw, way.yaw - rig.TopAim.yaw, step, left, right );
		TopPitch = TopPitch.Approach( Math.Clamp( MathX.DeltaDegrees( rig.TopAim.pitch, way.pitch ), -up, down ), step );
	}

	static float Turn( float now, float wanted, float step, float left, float right )
	{
		if ( left >= 180 && right >= 180 ) return Angles.NormalizeAngle( now + Math.Clamp( MathX.DeltaDegrees( now, wanted ), -step, step ) );
		return now.Approach( Math.Clamp( Angles.NormalizeAngle( wanted ), -right, left ), step );
	}

	void ShootBullet( WeaponFile gun, VehicleGun source, GameObject shooter, Vector3 from, Vector3 way )
	{
		way = (way + Vector3.Random * MathF.Tan( BulletSpread.DegreeToRadian() )).Normal;
		var hit = Scene.Trace.Ray( from, from + way * BulletReach ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).Run();
		ShowBullet( source == TopGun, hit.EndPosition, hit.Normal, hit.GameObject, hit.Hit );
		EnemySoldier.Hear( Scene, shooter, WorldPosition );
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
		var place = GunHit.PlaceOf( hit.Hitbox );
		var damage = new DamageInfo { Damage = gun.Damage * gun.ShareAt( hit.Distance ) * GunHit.ScaleAt( place ), Attacker = shooter, Weapon = source.GameObject, Origin = from, Position = hit.HitPosition, Hitbox = hit.Hitbox, Impulse = way * 6000 };
		damage.Tags.Add( "bullet" );
		if ( GunHit.IsHead( place ) ) damage.Tags.Add( GunHit.HeadTag );
		hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	/// <summary>Whether a gun points at something by now.</summary>
	internal bool IsOnTarget( SeatKind seat, Vector3 at, float degrees )
	{
		if ( Rig is not { } rig || _pose.Length != rig.Count ) return false;
		var barrel = PlaceOf( rig, seat == SeatKind.Gunner ? "tag_secondary_flash" : "tag_flash" );
		return Vector3.GetAngle( barrel.Rotation.Forward, at - barrel.Position ) < degrees;
	}

	/// <summary>Seconds until the big gun is ready, and how far along that is.</summary>
	internal (float Left, float Share) Loading => Kind?.MainGun is { } gun && !Loaded ? (Loaded, 1 - Math.Clamp( Loaded / gun.FireTime, 0, 1 )) : (0, 1);
	internal float HeatOf( SeatKind seat ) => seat == SeatKind.Gunner ? TopHeat : SideHeat;
}
