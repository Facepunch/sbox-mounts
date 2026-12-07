using Sandbox.Npcs.Layers;

namespace GoldSrc.HalfLife;

[Title( "Apache" ), Category( "Half-Life" )]
[Alias( "GoldSrc.HalfLifeApache" )]
[NpcDefinition( "monster_apache", "apache", MonsterClass.HumanMilitary, 250, 52, 52, 265, EasyHealth = 150, HardHealth = 400, MetalBody = true, Attack = NpcAttack.Bullet, Damage = 10, Range = 4092, Movement = NpcMovement.Flying, ProjectileModel = "hvr" )]
public sealed class Apache : ApacheNpc;

[Hide]
public abstract class ApacheNpc : Aircraft
{
	internal override float ViewDot => -0.707f;
	internal override int WaitFlags => 4 | 64;
	Maps.PathNode _flightGoal;
	bool _routeStarted;

	internal override float SightRange => 4092;

	internal override float SpeedPerPitchStep => 50;
	internal override float RotorAttenuation => 0.3f;
	internal override string RotorSample => "apache/ap_rotor2.wav";
	internal override string DebrisModel => "metalplategibs_green";
	internal override float HoverClearance => 240;
	internal virtual string GunSample => "turret/tu_fire1.wav";
	internal virtual bool FollowFlightPath( GameObject enemy ) => false;
	internal virtual bool UsesFlightAttitude => false;
	internal virtual void OnAircraftGunFired() { }
	internal virtual FlightAim RememberedFlightAim => default;

	internal readonly record struct FlightAim( Vector3 Point, float LastSeenAgo, float AcquiredAgo )
	{
		internal bool CanFireGun => LastSeenAgo < 1 && AcquiredAgo > 2;
		internal bool CanFireRockets => LastSeenAgo < 60;
	}

	readonly MountedGun _gun = new();
	[Sync( SyncFlags.FromHost )] Angles GunAim { get; set; }
	[Sync( SyncFlags.FromHost )] float NosePitch { get; set; }
	TimeUntil _nextThink, _nextRocket;
	TimeSince _tracking;
	GameObject _enemy;
	int _rockets = 10, _smokePuffs;
	bool _loaded;

	internal override void OnModelLoaded( ModelLoader loader )
	{
		_gun.Bind( loader, Renderer );
		Animation.TurnsBody = false;
		if ( Movement is FlyingLayer flight ) flight.HoverHeight = GetComponent<AircraftMapActor>() is { Target.Length: > 0 } ? 0 : HoverClearance;
		_loaded = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !_loaded ) return;
		Renderer.LocalRotation = UsesFlightAttitude ? Rotation.Identity : Rotation.FromPitch( NosePitch );
		_gun.Pose( Renderer, GunAim );
	}

	protected override void Think()
	{
		if ( !_loaded || WaitingForTrigger || !FlightActive || _nextThink > 0 ) return;
		_nextThink = 0.1f;
		if ( _smokePuffs > 0 || Game.Random.Int( 0, 99 ) > Health )
		{
			Blast.Smoke( WorldPosition + Vector3.Down * 32, Game.Random.Float( 2, 2.9f ), Definition.Mount );
			if ( _smokePuffs > 0 ) _smokePuffs--;
		}

		if ( !UsesFlightAttitude && _rockets % 2 == 1 ) LaunchRocket();
		var enemy = FindVisibleEnemy();
		var followingPath = FollowFlightPath( enemy );
		if ( !_routeStarted )
		{
			_routeStarted = true;
			if ( GetComponent<AircraftMapActor>() is { } actor && actor.Map.IsValid() )
				_flightGoal = actor.Map.Find( actor.Target ) as Maps.PathNode;
		}
		if ( _flightGoal.IsValid() && WorldPosition.Distance( _flightGoal.WorldPosition ) < 128 )
			_flightGoal = _flightGoal.Next;
		if ( _flightGoal.IsValid() )
			Movement?.MoveTo( _flightGoal.WorldPosition, 24, Definition.Speed, enemy );
		followingPath |= _flightGoal.IsValid();
		if ( UsesFlightAttitude )
		{
			AttackAlongFlightPath( enemy.IsValid() );
			return;
		}
		if ( !enemy.IsValid() )
		{
			_enemy = null;
			if ( !followingPath ) Movement?.Stop();
			return;
		}
		if ( _enemy != enemy ) _tracking = 0;
		_enemy = enemy;
		var point = enemy.GetBounds().Center;
		if ( !followingPath )
		{
			var away = (WorldPosition - point).WithZ( 0 ).Normal;
			Movement?.MoveTo( point + away * 700, 24, Definition.Speed, enemy );
			var bearing = (point - WorldPosition).EulerAngles;
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.FromYaw( bearing.yaw ), 0.12f );
		}
		var rackCenter = WorldPosition + Vector3.Down * 118;
		if ( !UsesFlightAttitude )
			NosePitch = NosePitch.Approach( (point - rackCenter).EulerAngles.Normal.pitch.Clamp( -15, 35 ), 4 );
		AimGun( point, _tracking > 2 );

		if ( _nextRocket > 0 || _rockets % 2 != 0 ) return;
		var velocity = (Movement as FlyingLayer)?.Velocity ?? Vector3.Zero;
		var course = (AircraftAttitude.Forward * 800 + velocity).Normal;
		if ( course.Dot( (point - rackCenter).Normal ) <= 0.965f ) return;
		var hit = Scene.Trace.Ray( rackCenter, rackCenter + course * 4096 ).IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( hit.Hit && hit.EndPosition.Distance( point ) < 512 ) LaunchRocket();
	}

	void AttackAlongFlightPath( bool seesEnemy )
	{
		var aim = RememberedFlightAim;
		if ( aim.CanFireGun ) AimGun( aim.Point, true );

		if ( _rockets % 2 == 1 )
		{
			LaunchRocket();
			return;
		}

		var forward = WorldRotation.Forward;
		var velocity = (Movement as FlyingLayer)?.Velocity ?? Vector3.Zero;
		if ( _nextRocket > 0 || !aim.CanFireRockets || forward.z >= 0 || forward.Dot( velocity ) <= -100 ) return;

		var course = (forward * 800 + velocity).Normal;
		if ( seesEnemy && course.Dot( (aim.Point - WorldPosition).Normal ) <= 0.965f ) return;

		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + course * 4096 ).IgnoreGameObjectHierarchy( GameObject );
		if ( seesEnemy ) trace = trace.WithoutTags( "npc", "player", "playercontroller" );
		if ( trace.Run().EndPosition.Distance( aim.Point ) < 512 ) LaunchRocket();
	}

	void AimGun( Vector3 point, bool canFire )
	{
		var pivot = Renderer.GetAttachment( "attachment2" )?.Position ?? WorldPosition;
		var direction = (point - pivot).Normal;
		var desired = (AircraftAttitude.Inverse * direction).EulerAngles.Normal;
		GunAim = new Angles( GunAim.pitch.Approach( desired.pitch.Clamp( -10, 45 ), 12 ), GunAim.yaw.Approach( desired.yaw.Clamp( -90, 90 ), 12 ), 0 );
		var barrel = Renderer.GetAttachment( "attachment1" )?.Position ?? pivot;
		var aim = (barrel - pivot).Normal;
		if ( !canFire || aim.Dot( direction ) <= 0.98f ) return;

		TraceBullets( barrel, barrel + aim * 8192, 1, Definition.Damage, 0.0349f, 8192, tracerFrequency: 1 );
		if ( GunSample is { } sample ) PlayGunshot( sample, barrel, attenuation: 0.3f );
		OnAircraftGunFired();
	}

	Rotation AircraftAttitude => UsesFlightAttitude ? WorldRotation : WorldRotation * Rotation.FromPitch( NosePitch );

	void LaunchRocket()
	{
		var basis = AircraftAttitude;
		var side = _rockets % 2 == 0 ? 1 : -1;
		var port = (_rockets % 5) switch { 0 => basis.Right, 1 => basis.Left, 2 => basis.Up, 3 => basis.Down, _ => Vector3.Zero };
		var source = WorldPosition + basis.Forward * 31.5f + basis.Right * (105 * side) + basis.Down * 118.5f + port * 10;
		Blast.Smoke( source, 2, Definition.Mount );
		if ( UsesFlightAttitude )
			NpcProjectile.Fire<HelicopterRocket>( GameObject, ProjectilePath, Definition.Damage, null, source, basis.Forward, null );
		else
			NpcProjectile.Fire<HelicopterRocket>( GameObject, ProjectilePath, HelicopterRocket.BlastDamage, null, source, basis.Forward, null );
		_rockets--;
		if ( _rockets == 0 )
		{
			_nextRocket = 10;
			_rockets = 10;
		}
		else _nextRocket = 0.5f;
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		var info = damage.DamageInfo;
		if ( info.Weapon?.GetComponent<HelicopterRocket>()?.Shooter == GameObject ) { damage.Cancelled = true; return; }
		if ( HitStudioModel( info ) )
		{
			if ( HitGroups( info ).Has( "hitgroup_6" ) && (info.Tags.Has( "bullet" ) || info.Tags.Has( "club" ) || info.Tags.Has( "energybeam" )) )
			{
				damage.Cancelled = true;
				return;
			}
			if ( damage.AcceptedDamage <= 50 && !HitGroups( info ).Has( "hitgroup_1" ) && !HitGroups( info ).Has( "hitgroup_2" ) )
			{
				ArmorRicochet.Show( info.Position, 2 );
				damage.Cancelled = true;
				return;
			}
			_smokePuffs = 3 + (int)(damage.AcceptedDamage / 5);
		}
		if ( info.Tags.Has( "blast" ) || info.Tags.Has( "explosion" ) ) damage.AcceptedDamage *= 2;
	}
}
