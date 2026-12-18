using System;

namespace Source1.JabroniBrawl;

public sealed class Chainsaw : Weapon
{
	const string SoundPrefix = "JB.Weapon.Chainsaw.";
	const string AttackClip = "attack";
	const float Reach = 128;
	const float BladeHalfSize = 0.5f;
	const float ActorHitInterval = 0.05f;
	const float JumpCooldown = 0.25f;
	const float PullAcceleration = 1600;
	const float DesiredClearance = 8;
	const float MaxPushOut = 100;
	const float MaxSideCorrection = 30;

	[Sync( SyncFlags.FromHost )] public bool Revving { get; private set; }

	enum Motor { Off, Starting, Idle, FullThrottle }

	Motor _motor;
	SoundHandle _idleLoop;
	SoundHandle _throttleLoop;
	bool _jumpHeld;
	bool _wasCuttingSurface;
	bool _wasAnimating;
	TimeUntil _nextActorHit;
	TimeUntil _resumePull;
	TimeUntil _nextAttackClip;

	public Chainsaw()
	{
		UsesAmmo = false;
		DeployTime = 0.667f;
		PrimaryDelay = ActorHitInterval;
	}

	internal override bool ShouldPlayIdle => !Revving;
	public override bool CanPrimaryAttack() => !IsDeploying && !Revving && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_ = WeaponSetup.ConfigureWeapon( this );
	}

	public override void PrimaryAttack() => SetThrottle( true );

	protected override void OnControl()
	{
		base.OnControl();
		_jumpHeld = Input.Down( "jump" );
		if ( Revving && !Input.Down( "attack1" ) ) SetThrottle( false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SetThrottle( bool active )
	{
		if ( !IsActive || !HasOwner || Revving == active || active && IsDeploying ) return;
		Revving = active;
		_nextActorHit = 0;
		if ( active ) PresentAttack();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentAttack()
	{
		TimeSinceShoot = 0;
		(WeaponModel as WeaponWorldModel)?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Revving || !IsActive || Owner is not { IsValid: true } player )
		{
			_wasCuttingSurface = false;
			return;
		}

		var aim = player.EyeTransform.ForwardRay;
		var trace = Scene.Trace.Ray( aim, Reach ).IgnoreGameObjectHierarchy( player.GameObject )
			.WithoutTags( "trigger", "projectile" );
		var line = trace.Run();
		if ( Networking.IsHost )
		{
			var contact = line.Hit ? line : trace.Size( Vector3.One * (BladeHalfSize * 2) ).Run();
			if ( contact.Hit && !contact.StartedSolid ) Cut( aim, contact );
		}

		// The player controller integrates its body on the owning peer.
		if ( !player.IsProxy && player.Body.IsValid() ) MoveAlongSurface( player, aim.Forward, line );
	}

	void Cut( Ray aim, SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) ) return;
		if ( IsActor( contact.GameObject ) )
		{
			if ( _nextActorHit > 0 ) return;
			_nextActorHit = ActorHitInterval;
		}

		contact.Direction = aim.Forward;
		BaseCombatWeapon.ShootBullet( contact, Setup.Data?.ScriptDamage ?? 10, 100, Attacker, GameObject,
			[DamageTags.Melee, "slash"], hitboxTags: false );
		PresentCut( new ShotEffect( contact.HitPosition, true, contact.Normal, contact.GameObject,
			ImpactSurface( contact ), aim.Position ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PresentCut( ShotEffect shot )
	{
		if ( !Application.IsDedicatedServer )
			BaseCombatWeapon.ImpactEffect( shot, (shot.HitPosition - (shot.Origin ?? shot.HitPosition)).Normal );
	}

	static bool IsActor( GameObject target ) => target?.GetComponentInParent<PlayerController>().IsValid() == true
		|| target?.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() == true;

	void MoveAlongSurface( PlayerController player, Vector3 forward, SceneTraceResult contact )
	{
		var cuttingSurface = contact.Hit && !contact.StartedSolid && !contact.HasTag( "source1_sky" ) && !IsActor( contact.GameObject );
		var canJump = cuttingSurface && _wasCuttingSurface;
		_wasCuttingSurface = cuttingSurface;
		if ( !cuttingSurface ) return;

		var normal = contact.Normal;
		var velocity = player.Body.Velocity;
		if ( canJump && _jumpHeld )
		{
			_resumePull = JumpCooldown;
			player.PreventGrounding( JumpCooldown );
			player.Body.Velocity = (forward - 2 * forward.Dot( normal ) * normal) * velocity.Length;
			return;
		}
		if ( _resumePull > 0 ) return;

		var body = player.Body.GetWorldBounds();
		var separation = (body.Center - contact.HitPosition).Dot( normal ) - (body.Size * 0.5f).Dot( normal.Abs() );
		var gap = separation - DesiredClearance;
		var accelerated = velocity + forward * (PullAcceleration * Time.Delta);
		var normalSpeed = accelerated.Dot( normal );
		var tangent = accelerated - normal * normalSpeed;
		var side = forward.Cross( normal ).Normal;
		tangent -= side * tangent.Dot( side ).Clamp( -MaxSideCorrection, MaxSideCorrection );

		// Keep the hull eight units clear. Too close pushes out, otherwise cap forward travel at the gap.
		var approach = gap < 0 ? MathF.Min( -gap / Time.Delta, MaxPushOut ) : MathF.Min( 0, MathF.Max( normalSpeed, -gap / Time.Delta ) );
		player.PreventGrounding( Time.Delta * 2 );
		player.Body.Velocity = tangent + normal * approach;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;

		var state = !IsActive || !HasOwner ? Motor.Off : IsDeploying ? Motor.Starting : Revving ? Motor.FullThrottle : Motor.Idle;
		UpdateMotor( state );
		if ( WeaponModel is SourceViewModel view )
		{
			if ( Revving && _nextAttackClip <= 0 )
			{
				var duration = Setup.ViewModel is { } model ? WeaponClips.Duration( model, AttackClip ) : 0;
				_nextAttackClip = duration > 0 ? duration : 0.667f;
				view.OnThrow( AttackClip );
			}
			else if ( !Revving && _wasAnimating )
			{
				_nextAttackClip = 0;
				view.OnThrow( "idle" );
			}
			_wasAnimating = Revving;
		}
	}

	void UpdateMotor( Motor state )
	{
		if ( _motor == state ) return;
		_motor = state;
		if ( Application.IsDedicatedServer ) return;

		if ( state is Motor.Off or Motor.Starting )
		{
			StopMotorLoops();
			PlayMotor( state == Motor.Off ? "Stop" : "Start" );
			return;
		}

		// The idle motor keeps running underneath the throttle sound.
		_idleLoop ??= PlayMotor( "Idle" );
		if ( state == Motor.FullThrottle ) _throttleLoop ??= PlayMotor( "FullThrottle" );
		else
		{
			_throttleLoop?.Stop();
			_throttleLoop = null;
		}
	}

	SoundHandle PlayMotor( string role ) => Sounds.Sound( SoundPrefix + role, Mount.GameId ) is { } sound
		? Sounds.PlayWeaponSound( this, sound ) : null;

	void StopMotorLoops()
	{
		_idleLoop?.Stop();
		_throttleLoop?.Stop();
		_idleLoop = _throttleLoop = null;
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) Revving = false;
		UpdateMotor( Motor.Off );
		_wasAnimating = _jumpHeld = _wasCuttingSurface = false;
		_nextAttackClip = _resumePull = 0;
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Revving = false;
		UpdateMotor( Motor.Off );
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		StopMotorLoops();
		base.OnDestroy();
	}
}
