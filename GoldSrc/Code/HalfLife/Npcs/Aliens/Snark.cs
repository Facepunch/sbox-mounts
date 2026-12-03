using System.Runtime.CompilerServices;

namespace GoldSrc.HalfLife;

[Title( "Snark" ), Category( "Half-Life" )]
[Alias( "GoldSrc.HalfLifeSnark" )]
[NpcDefinition( "monster_snark", "w_squeak", MonsterClass.AlienWeapon, 2, 4, 8, 300,
	Movement = NpcMovement.Bouncing, Damage = 10, IdleSequence = "run", Blood = BloodColor.Yellow )]
public sealed class Snark : ClassicSnark;

[Hide]
public abstract class ClassicSnark : Npc, Component.ICollisionListener
{
	internal override float ViewDot => 0;
	internal override float SightRange => 512;

	const float Fuse = 15, PopDamage = 5;

	sealed class BounceSounds
	{
		public TimeUntil Ready;
	}

	static readonly ConditionalWeakTable<Scene, BounceSounds> BounceSoundsByScene = new();
	internal override void DeathSound() => EmitSound( Sounds.Death, WorldPosition, attenuation: 0.5f );

	internal override NpcSounds Sounds { get; } = new( Death: "squeek/sqk_blast1.wav" );

	[Sync( SyncFlags.FromHost )] TimeUntil Detonation { get; set; }
	[Sync( SyncFlags.FromHost )] float BlastDamage { get; set; } = PopDamage;

	internal override MonsterClass Classification => _enemy.IsValid() && _enemy.GetComponent<ClassicSnark>() is null && ClassOf( _enemy ) is MonsterClass.Player or MonsterClass.HumanPassive or MonsterClass.HumanMilitary
		? MonsterClass.AlienMilitary : MonsterClass.AlienWeapon;
	internal virtual bool CanBite( Component victim ) => victim is not ClassicSnark;

	Rigidbody _body;
	PhysicsFilter _launchFilter;
	Vector3? _launchVelocity;
	[Property] internal GameObject Thrower { get; set; }
	protected GameObject DamageAttacker => Thrower.IsValid() ? Thrower : GameObject;
	GameObject _enemy;
	Vector3 _heading, _previousPosition;
	TimeUntil _nextHunt, _nextTouch, _nextBite, _nextWaterCheck;
	bool _touched, _warned;
	[Sync( SyncFlags.FromHost )] Vector2 TumbleRate { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince TumbleStart { get; set; }

	internal void Launch( Vector3 velocity )
	{
		var ownerBody = Thrower?.GetComponent<PlayerController>()?.Body;
		if ( !_touched && ownerBody.IsValid() )
		{
			_launchFilter ??= GameObject.AddComponent<PhysicsFilter>();
			_launchFilter.Body = ownerBody.GameObject;
		}
		if ( _body.IsValid() ) _body.Velocity = velocity;
		else _launchVelocity = velocity;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			Detonation = Fuse;
			BounceSoundsByScene.GetOrCreateValue( Scene ).Ready = 0;
		}
		base.OnStart();
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		_body = GetComponent<Rigidbody>();
		if ( !Networking.IsHost ) return;
		var hull = GetComponentInChildren<BoxCollider>();
		hull.Elasticity = 0.5f;
		hull.Friction = 0.5f;
		_body.GravityScale = 0.5f;
		_body.Gravity = true;
		_body.MotionEnabled = true;
		// GoldSrc bounces an axis-aligned box. Only the visual model tumbles.
		_body.Locking = new PhysicsLock { Pitch = true, Roll = true, Yaw = true };
		if ( _launchVelocity is { } velocity )
		{
			_body.Velocity = velocity;
			_launchVelocity = null;
		}
		_previousPosition = WorldPosition;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Renderer.IsValid() )
			Renderer.LocalRotation = new Angles( TumbleRate.x * TumbleStart, 0, TumbleRate.y * TumbleStart ).ToRotation();
		if ( !Networking.IsHost || Health <= 0 ) return;
		if ( Detonation <= 0 ) { Health = 0; return; }
		if ( !_warned && Detonation <= 0.5f )
		{
			_warned = true;
			EmitSound( "squeek/sqk_die1.wav", WorldPosition, pitch: Game.Random.Int( 100, 163 ) * 0.01f );
			EmitStimulus( "combat", radius: 256, lifetime: 0.25f );
		}
	}

	internal override StudioSequence MovementSequence( float speed ) => RestSequence;

	protected override void Think()
	{
		if ( !_body.IsValid() || PhysicsCarrier.IsValid() ) return;
		if ( _nextWaterCheck <= 0 )
		{
			_nextWaterCheck = 0.1f;
			var submerged = WaterBody.Find( Scene, WorldPosition ).IsValid();
			_body.Gravity = !submerged;
			if ( submerged ) _body.Velocity = _body.Velocity * 0.9f + Vector3.Up * 8;
		}
		if ( !_touched || _nextHunt > 0 ) return;
		_nextHunt = 2;
		if ( !IsLiveTarget( _enemy ) ) _enemy = FindVisibleEnemy();
		var velocity = _body.Velocity;
		if ( _enemy.IsValid() )
		{
			var eye = TargetEyePosition( _enemy );
			var hit = Scene.Trace.Ray( EyePosition, eye ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( !hit.Hit || hit.GameObject?.Root == _enemy.Root ) _heading = (eye - WorldPosition).Normal;
			velocity = velocity * System.MathF.Min( 50 / (velocity.Length + 10), 1.2f ) + _heading * Definition.Speed;
		}
		if ( _previousPosition.DistanceSquared( WorldPosition ) < 1 )
			velocity = new Vector3( Game.Random.Float( -100, 100 ), Game.Random.Float( -100, 100 ), velocity.z );
		_previousPosition = WorldPosition;
		_body.Velocity = velocity;
		var grounded = System.MathF.Abs( velocity.z ) < 30 && Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * 2 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit;
		if ( grounded ) TumbleRate = Vector2.Zero;
		else if ( TumbleRate == Vector2.Zero ) TumbleRate = new Vector2( Game.Random.Float( -100, 100 ), Game.Random.Float( -100, 100 ) );
		TumbleStart = 0;
		if ( velocity.WithZ( 0 ).LengthSquared > 1 ) WorldRotation = Rotation.LookAt( velocity.WithZ( 0 ) );
	}

	void ICollisionListener.OnCollisionStart( Collision collision ) => Touch( collision );
	void ICollisionListener.OnCollisionUpdate( Collision collision ) => Touch( collision );

	void Touch( Collision collision )
	{
		if ( !Networking.IsHost || Health <= 0 || !_body.IsValid() || collision.Other.IsTrigger ) return;
		var other = collision.Other.GameObject;
		if ( !_touched && other.IsValid() && Thrower.IsValid() && other.Root == Thrower.Root ) return;

		if ( !_touched )
		{
			_touched = true;
			_launchFilter?.Destroy();
			_launchFilter = null;
			WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() );
		}
		if ( TumbleRate != Vector2.Zero ) TumbleStart = 0;
		if ( _nextTouch > 0 ) return;
		_nextTouch = 0.1f;
		_nextHunt = 0;
		var pitch = (155 - 60 * (float)Detonation / Fuse) * 0.01f;
		if ( _nextBite <= 0 && other?.GetComponentInParent<IDamageable>() is Component victim && CanBite( victim ) )
		{
			_nextBite = 0.5f;
			OnBite( other );
			var hit = new DamageInfo { Damage = Definition.Damage, Attacker = DamageAttacker, Weapon = GameObject, Origin = WorldPosition, Position = collision.Contact.Point };
			hit.Tags.Add( "slash" );
			((IDamageable)victim).OnDamage( hit );
			EmitSound( "squeek/sqk_deploy1.wav", WorldPosition, pitch: pitch );
		}
		if ( !TryReserveBounceSound() ) return;
		var grounded = System.MathF.Abs( collision.Contact.Normal.z ) > 0.7f && System.MathF.Abs( _body.Velocity.z ) < 30;
		if ( !grounded ) EmitSound( "squeek/sqk_hunt", WorldPosition, pitch: pitch );
		EmitStimulus( "combat", radius: grounded ? 100 : 256, lifetime: grounded ? 0.1f : 0.25f );
	}

	bool TryReserveBounceSound()
	{
		var sounds = BounceSoundsByScene.GetOrCreateValue( Scene );
		var multiplayer = Networking.IsActive && (Application.IsDedicatedServer || Networking.MaxPlayers > 1 || Connection.All.Count > 1);
		if ( multiplayer && sounds.Ready > 0 ) return false;
		sounds.Ready = 0.5f;
		return true;
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		BloodEffects.Spray( Definition.Blood, WorldPosition, 80 );
		Detonate();
		base.OnDeath( death );
	}

	internal virtual void OnBite( GameObject other ) => BlastDamage += PopDamage;

	internal virtual void Detonate()
	{
		EmitSound( "common/bodysplat.wav", WorldPosition, 0.75f, 2 );
		Blast.DamageInRadius( GameObject, DamageAttacker, WorldPosition, BlastDamage, BlastDamage * 2.5f, "blast" );
	}

	protected override GameObject CreateCorpse() => null;
}
