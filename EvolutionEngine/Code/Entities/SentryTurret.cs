using System;
using Sandbox.Npcs;

namespace EvolutionEngine;

/// <summary>A gun that turns to its enemies and shoots them. The game stores no weapon for this model, so its strength is ours.</summary>
[Title( "Sentry Turret" ), Category( "Warframe" )]
public sealed class SentryTurret : Component, Component.IDamageable, IPowered
{
	const float SearchInterval = 0.3f;
	const float TurnSpeed = 120;
	const float MaxPitch = 35;

	/// <summary>The ends of its two barrels.</summary>
	static readonly Vector3[] Muzzles = [new( 58, 0, 11.7f ), new( 58, 0, -14.8f )];

	/// <summary>Whether it attacks players and their friends instead of defending them.</summary>
	[Property] public bool Hostile { get; set; }
	[Property] public GameObject Mount { get; set; }
	[Property] public GameObject Gun { get; set; }
	[Property] public float Range { get; set; } = 1500;
	[Property] public float Damage { get; set; } = 5;
	[Property] public float FireInterval { get; set; } = 0.12f;
	[Property] public float Spread { get; set; } = 0.02f;
	[Property] public float MaxHealth { get; set; } = 300;
	[Property, Sync( SyncFlags.FromHost )] public float Health { get; set; } = 300;
	[Property, Sync( SyncFlags.FromHost )] public bool Powered { get; set; } = true;

	/// <summary>Where the gun points, relative to the turret.</summary>
	[Sync( SyncFlags.FromHost )] Angles Aim { get; set; }

	GameObject _target;
	TimeUntil _nextSearch;
	TimeUntil _nextShot;
	int _muzzle;
	bool _destroyed;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _destroyed || damage.Damage <= 0 ) return;
		Health -= damage.Damage;
		if ( Health > 0 ) return;
		_destroyed = true;
		EntityEffects.Explode( GameObject, damage.Attacker, Gun.WorldPosition, 200, 40 );
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( !Mount.IsValid() || !Gun.IsValid() ) return;
		// The host moves in steps. This hides them.
		Mount.LocalRotation = Rotation.Slerp( Mount.LocalRotation, Rotation.FromYaw( Aim.yaw ), Time.Delta * 20 );
		Gun.LocalRotation = Rotation.Slerp( Gun.LocalRotation, Rotation.FromPitch( Aim.pitch ), Time.Delta * 20 );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Gun.IsValid() ) return;
		if ( !Powered )
		{
			_target = null;
			Turn( new Angles( MaxPitch, Aim.yaw, 0 ) );
			return;
		}
		if ( _nextSearch <= 0 )
		{
			_nextSearch = SearchInterval;
			_target = FindTarget();
		}
		if ( !_target.IsValid() ) return;

		var pivot = Gun.WorldPosition;
		var direction = WorldRotation.Inverse * (AimPoint( _target ) - pivot).Normal;
		var wanted = Rotation.LookAt( direction ).Angles();
		wanted.pitch = wanted.pitch.Clamp( -MaxPitch, MaxPitch );
		Turn( wanted );
		var forward = WorldRotation * Aim.ToRotation().Forward;
		if ( _nextShot <= 0 && forward.Dot( WorldRotation * direction ) > 0.99f ) Shoot( pivot, WorldRotation * Aim.ToRotation() );
	}

	void Turn( Angles wanted )
	{
		float step = TurnSpeed * Time.Delta;
		float yaw = Angles.NormalizeAngle( wanted.yaw - Aim.yaw ).Clamp( -step, step );
		float pitch = Angles.NormalizeAngle( wanted.pitch - Aim.pitch ).Clamp( -step, step );
		Aim = new Angles( Aim.pitch + pitch, Angles.NormalizeAngle( Aim.yaw + yaw ), 0 );
	}

	/// <summary>At the chest. The middle of the bounds is between the legs, and shifts to the side with what the target holds.</summary>
	static Vector3 AimPoint( GameObject target )
	{
		var bounds = target.GetBounds();
		return target.WorldPosition.WithZ( bounds.Mins.z + bounds.Size.z * 0.62f );
	}

	GameObject FindTarget()
	{
		var enemies = Scene.GetAll<BaseNpc>().Where( x => (x.Faction is Factions.Enemy or Factions.Monster) != Hostile ).Select( x => x.GameObject );
		if ( Hostile ) enemies = enemies.Concat( Scene.GetAll<PlayerController>().Select( x => x.GameObject ) );
		return enemies.Where( x => x.WorldPosition.Distance( WorldPosition ) < Range && EntityEffects.HealthOf( x ) is { Health: > 0 } )
			.OrderBy( x => x.WorldPosition.Distance( WorldPosition ) )
			.FirstOrDefault( x => EntityEffects.CanSee( GameObject, Gun.WorldPosition, x, AimPoint( x ) ) );
	}

	void Shoot( Vector3 pivot, Rotation aim )
	{
		_nextShot = FireInterval;
		_muzzle = (_muzzle + 1) % Muzzles.Length;
		var muzzle = pivot + aim * Muzzles[_muzzle];
		var direction = (aim.Forward + Vector3.Random * Spread).Normal;
		// From the back of the barrel, or it would shoot past whatever stands closer than the muzzle and through thin walls.
		var breech = pivot + aim * Muzzles[_muzzle].WithX( 0 );
		var trace = Scene.Trace.Ray( breech, breech + direction * Range * 1.5f ).IgnoreGameObjectHierarchy( GameObject )
			.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes( true ).Run();
		BaseCombatWeapon.ShootBullet( trace, Damage, 100, GameObject, GameObject, new TagSet( ["bullet"] ) );
		ShowShot( muzzle, trace.EndPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowShot( Vector3 from, Vector3 to )
	{
		EntityEffects.Flash( Scene, from, to, new Color( 1, 0.6f, 0.2f ), 0.8f );
		EntityEffects.PlaySound( WorldPosition, "weapons/sniper/sounds/m700_shot.sound" );
	}
}
