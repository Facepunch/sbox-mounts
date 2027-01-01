using System;
using Sandbox.Npcs;
using Source1.Portals;

namespace Source1.Portal;

/// <summary>Targets and fires from the animated barrels of a physics prop.</summary>
[Title( "Aperture Sentry Turret" )]
public sealed partial class Sentry : Component, Component.IDamageable, Component.ICollisionListener, IMapInput, IMapOutputs
{
	const float Range = 1500;
	enum Mode { Idle, Deploy, Track, Search, Retire, Held, Tipping, Shutdown, Disabled }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool StartInactive { get; set; }
	[Property] public bool FastRetire { get; set; }
	[Property] public bool OutOfAmmo { get; set; }
	[Property] public bool ApplyBulletForce { get; set; } = true;
	[Property] public Doo OnTipped { get; set; }
	[Property] public Doo OnDeploy { get; set; }
	[Property] public Doo OnRetire { get; set; }

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnTipped = output( "OnTipped", true );
		OnDeploy = output( "OnDeploy", false );
		OnRetire = output( "OnRetire", false );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" => this.Call( nameof( TurnOn ) ),
		"disable" => this.Call( nameof( TurnOff ) ),
		"toggle" => this.Call( nameof( Toggle ) ),
		"depleteammo" => this.Call( nameof( DepleteAmmo ) ),
		"restoreammo" => this.Call( nameof( RestoreAmmo ) ),
		_ => null
	};

	public void TurnOn()
	{
		if ( State == Mode.Disabled && WorldRotation.Up.z >= 0.5f ) Enter( Mode.Idle );
	}

	public void TurnOff()
	{
		if ( State is Mode.Disabled or Mode.Shutdown or Mode.Tipping ) return;
		_target = null;
		Enter( Mode.Disabled );
	}

	public void Toggle()
	{
		if ( State == Mode.Disabled ) TurnOn();
		else TurnOff();
	}

	public void DepleteAmmo() => OutOfAmmo = true;
	public void RestoreAmmo() => OutOfAmmo = false;

	[Sync( SyncFlags.FromHost )] Mode State { get; set; }
	[Sync( SyncFlags.FromHost )] Angles Aim { get; set; }

	readonly AnimationPlayer _animation = new();
	SourceModelPoseLayerData _pitch, _yaw;
	static readonly (string, bool)[] Clips =
	[
		("idle", true), ("deploy", false), ("idlealert", true), ("fire", false), ("fire2", false),
		("retract", false), ("idle_eye_off", true)
	];
	TimeSince _elapsed;
	TimeUntil _nextShot, _thrashEnd, _nextComplaint, _nextScan, _nextTip;
	GameObject _target;
	PortalSurface _sightPortal;
	Portals.ChamberCarry _carry;
	float _searchSpeed, _damage = 3;
	bool _bottom;
	string _mount;

	protected override async void OnStart()
	{
		_carry = GetComponent<Portals.ChamberCarry>();
		_mount = MountContent.Of( GameObject );
		_searchSpeed = Game.Random.Float( 1, 1.4f );
		if ( !Networking.IsHost ) return;
		if ( StartInactive ) State = Mode.Disabled;
		if ( GetComponent<Rigidbody>() is { } body ) body.CollisionEventsEnabled = true;
		_damage = (await SkillData.Read( _mount )).Get( "sk_npc_dmg_pistol", 3 );
	}

	// A light pellet can topple a floor turret. Source suspends the upright
	// controller for two seconds and biases head-on impacts towards one leg.
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _nextTip > 0 || State is Mode.Held or Mode.Tipping or Mode.Shutdown or Mode.Disabled ) return;
		if ( _carry.IsValid() && _carry.Carrier.IsValid() ) return;
		var other = collision.Other.GameObject;
		if ( !other.IsValid() || other.GetComponentInParent<PlayerController>().IsValid() ) return;
		var incoming = other.GetComponentInParent<Rigidbody>();
		if ( !incoming.IsValid() || !incoming.MotionEnabled || incoming.Tags.Has( PortalSurface.ShadowTag ) ) return;
		var body = GetComponent<Rigidbody>();
		if ( !body.IsValid() || !body.MotionEnabled ) return;

		_nextTip = 2;
		var push = (WorldPosition - incoming.WorldPosition).WithZ( 0 ).Normal;
		if ( push.IsNearZeroLength ) push = WorldRotation.Right;
		if ( MathF.Abs( push.Dot( WorldRotation.Forward ) ) > 0.7f )
			push = (push + WorldRotation.Right).Normal;
		var spin = new Vector3( push.Dot( WorldRotation.Right ) < 0 ? -1.6f : 1.6f, Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ) );
		const float impulse = 135;
		body.Velocity += push * impulse;
		body.AngularVelocity += WorldRotation * spin * impulse.DegreeToRadian();
	}

	protected override void OnUpdate()
	{
		if ( !_animation.Ensure( Renderer, Clips ) || Renderer.GetAttachment( "eyes" ) is not { } eye ) return;
		if ( _yaw is null )
		{
			var poses = Renderer.Model.GetData<SourceModelPoseLayerData[]>();
			_pitch = poses?.FirstOrDefault( x => x.Parameter == "aim_pitch" );
			_yaw = poses?.FirstOrDefault( x => x.Parameter == "aim_yaw" );
		}
		if ( Networking.IsHost ) UpdateGun( eye );
		Animate( eye );
	}

	void Enter( Mode next )
	{
		if ( next == State ) return;
		if ( next == Mode.Shutdown && State == Mode.Tipping )
			RunDoo( OnTipped, c => c.SetArgument( "user", GameObject ) );
		State = next;
		_elapsed = 0;
		Aim = default;
		if ( next == Mode.Deploy ) RunDoo( OnDeploy );
		if ( next == Mode.Retire ) RunDoo( OnRetire );
		if ( next == Mode.Tipping )
		{
			_thrashEnd = Game.Random.Float( 2, 2.5f );
			_nextShot = 0;
		}
	}

	GameObject FindTarget( Vector3 eye )
	{
		var sight = new TurretSight( GameObject, eye, Range, 0.4f );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( BaseNpc.IsLiveTarget( player.GameObject ) ) sight.Consider( player.GameObject, Npcs.CapturePoint( player.GameObject ) );
		foreach ( var npc in Scene.GetSystem<NpcSystem>().Npcs )
			if ( npc.Health > 0 && npc.Faction is Factions.Ally or Factions.Citizen or Factions.Monster )
				sight.Consider( npc.GameObject, Npcs.CapturePoint( npc.GameObject ) );
		_sightPortal = sight.Portal;
		return sight.Target;
	}

	void UpdateGun( Transform muzzle )
	{
		if ( State == Mode.Disabled ) return;
		if ( State == Mode.Shutdown )
		{
			if ( _elapsed >= _animation.ClipDuration( "retract" ) ) Enter( Mode.Disabled );
			return;
		}

		// A carried sentry looks around without tracking or firing at anyone.
		if ( _carry.IsValid() && _carry.Carrier.IsValid() )
		{
			if ( State != Mode.Held )
			{
				Enter( Mode.Held );
				_target = null;
				_nextShot = 0;
			}
			if ( _nextShot <= 0 )
			{
				Aim = new( Game.Random.Float( -15, 15 ), Game.Random.Float( -40, 40 ), 0 );
				_nextShot = Game.Random.Float( 0.25f, 0.75f );
			}
			return;
		}

		if ( WorldRotation.Up.Dot( Vector3.Up ) < 0.5f )
		{
			Enter( Mode.Tipping );
			if ( _thrashEnd <= 0 ) Enter( Mode.Shutdown );
			else if ( _nextShot <= 0 )
			{
				Fire( muzzle.Rotation, false, 0.05f );
				Aim = new( Game.Random.Float( -60, 60 ), Game.Random.Float( -60, 60 ), 0 );
			}
			return;
		}

		if ( State == Mode.Tipping ) Enter( Mode.Search );
		if ( _nextScan <= 0 )
		{
			_target = FindTarget( muzzle.Position );
			_nextScan = 0.1f;
		}
		var target = _target;
		if ( State == Mode.Idle )
		{
			if ( target.IsValid() ) Enter( Mode.Deploy );
			return;
		}
		if ( State == Mode.Retire )
		{
			if ( _elapsed >= _animation.ClipDuration( "retract" ) ) Enter( Mode.Idle );
			return;
		}
		if ( State == Mode.Deploy && _elapsed < _animation.ClipDuration( "deploy" ) ) return;

		if ( !target.IsValid() )
		{
			Enter( Mode.Search );
			var t = _elapsed * _searchSpeed;
			Aim = new( MathF.Sin( t * 1.5f ) * 20, MathF.Sin( t * 2.5f ) * 20, 0 );
			if ( _elapsed > (FastRetire ? 2 : 5) ) Enter( Mode.Retire );
			return;
		}

		var point = Npcs.CapturePoint( target );
		if ( _sightPortal is not null )
		{
			if ( !_sightPortal.IsValid() || !_sightPortal.IsLinked ) return;
			point = _sightPortal.Linked.ThroughPoint( point );
		}
		var delta = point - muzzle.Position;
		if ( State != Mode.Track )
		{
			Enter( Mode.Track );
			_nextShot = 2.5f * delta.LengthSquared / (Range * Range);
		}
		Aim = Rotation.LookAt( WorldRotation.Inverse * delta ).Angles();
		if ( _nextShot > 0 ) return;

		var forward = muzzle.Rotation.Forward;
		var close = delta.Length < 60;
		var dot = forward.Dot( delta.Normal );
		const float cos10 = 0.9848078f;
		if ( dot < (close ? 0.7071068f : cos10) ) return;
		if ( close && forward.WithZ( 0 ).Normal.Dot( delta.WithZ( 0 ).Normal ) < cos10 ) return;
		Fire( dot < cos10 ? muzzle.Rotation : Rotation.LookAt( delta ), Npcs.IsPlayer( target ), 0.1f );
	}

	static readonly string[] Barrels = ["LFT_Gun1_Muzzle", "RT_Gun1_Muzzle", "LFT_Gun2_Muzzle", "RT_Gun2_Muzzle"];
	static readonly TagSet BulletTags = new( ["bullet"] );

	void Fire( Rotation aim, bool player, float interval )
	{
		if ( OutOfAmmo )
		{
			DryFire();
			_nextShot = Game.Random.Float( 0, 1 ) > 0.5f ? Game.Random.Float( 1, 2.5f ) : interval;
			return;
		}
		_nextShot = interval;
		var pair = _bottom ? 2 : 0;
		_bottom = !_bottom;
		var left = Shoot( pair, out var leftCrossings );
		var right = Shoot( pair + 1, out var rightCrossings );
		PresentVolley( pair, left, right, leftCrossings, rightCrossings );

		BaseCombatWeapon.ShotEffect Shoot( int index, out byte crossings )
		{
			crossings = 0;
			if ( Renderer.GetAttachment( Barrels[index] ) is not { } muzzle ) return default;
			var start = muzzle.Position;
			// The model origin is at the feet and can settle slightly inside the ground.
			var center = WorldTransform.PointToWorld( Renderer.Model.Bounds.Center );
			if ( TurretSight.Trace( GameObject, center, start ).Run().Hit ) return default;
			// Source's four-degree cone and floor turret impulse scale.
			var spread = BulletWeapon.SampleSpreadDisk() * (player ? 0.0349f : 0.0698f);
			var direction = (aim.Forward + aim.Right * spread.x + aim.Up * spread.y).Normal;
			const float range = 16384;
			var shot = TurretSight.Trace( GameObject, start, start + direction * range ).AsBullet();
			if ( Scene.Get<PortalSurface>() is { } path )
				shot = path.TraceRay( shot, new Ray( start, direction ), range, 0, out _, out crossings );
			var trace = shot.Run();
			var damage = State == Mode.Track && Npcs.IsPlayer( trace.GameObject ) ? _damage * 3 : _damage;
			var force = ApplyBulletForce ? 667.973f * 0.4f * DamageForce.PushScale : 0;
			BaseCombatWeapon.ShootBullet( trace, damage, force, GameObject, GameObject, BulletTags );
			return new( trace.EndPosition, trace.Hit, trace.Normal, trace.GameObject, trace.Surface, trace.StartPosition );
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _nextComplaint > 0 || State is Mode.Disabled or Mode.Shutdown ) return;
		if ( !damage.Tags.Has( "bullet" ) || Npcs.IsPlayer( damage.Attacker ) ) return;
		_nextComplaint = 3;
		Complain();
	}

	protected override void OnDestroy() => _animation.Dispose();
}
