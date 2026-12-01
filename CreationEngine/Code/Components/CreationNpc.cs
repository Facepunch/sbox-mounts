using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace CreationEngine;

/// <summary>
/// An actor that wanders about, and either fights or runs away. It has its weapon out only as it fights.
/// </summary>
[Title( "Creation Engine NPC" )]
[Category( "Creation Engine" )]
public sealed class CreationNpc : BaseNpc
{
	const string AttackTrigger = "attack";
	const float FearTime = 6, WanderChance = 0.3f, WanderRadius = 250;
	const float AttackRecovery = 0.4f, DefaultAttackTime = 1;

	/// <summary>How long it keeps its weapon out for after a fight.</summary>
	const float SheatheDelay = 6;
	const float MoveThreshold = 10;

	/// <summary>In degrees a second.</summary>
	const float TurnThreshold = 25, TurnStopThreshold = 8;
	const float MinTurnRate = 0.5f, MaxTurnRate = 2.5f;

	/// <summary>Agents start over whenever they're told where to go.</summary>
	const float PathInterval = 0.4f;

	[Property] public bool Cowardly { get; set; }

	/// <summary>Keeps away from people.</summary>
	[Property] public bool Skittish { get; set; }

	[Property] public float Damage { get; set; } = 5;
	[Property] public float Reach { get; set; } = 50;

	/// <summary>How fast it goes before it's running.</summary>
	[Property] public float RunThreshold { get; set; }

	[Property] public CreationMoves Moves { get; set; } = new();

	/// <summary>How it moves with its weapon out, or null if that's no different.</summary>
	[Property] public CreationMoves ArmedMoves { get; set; }

	/// <summary>What it fights with, or null if it has nothing but itself.</summary>
	[Property] public CreationWeapon Weapon { get; set; }

	/// <summary>What it's doing with a weapon that shoots.</summary>
	public enum RangedPose { None, Draw, Hold, Release }

	/// <summary>How much of its weapon's range it stops at, and how long it aims for at least before shooting again.</summary>
	const float ShootingRange = 0.8f, ShootingInterval = 0.5f;

	GameObject scaredOf, victim;
	MeleeAttack attack;
	int nextHit;
	float lastYaw, turning;
	bool isTurning;
	RangedPose pose;
	TimeSince sinceAttack;
	TimeUntil fearEnds, nextAttack, nextPath, sheathes, attackAnimationEnds;

	bool HasWeapon => Weapon.IsValid() && Weapon.IsActive && Weapon.Holder == this;

	/// <summary>Whether it has its weapon out.</summary>
	public bool IsArmed => HasWeapon && Animation.IsValid() && Animation.WeaponStance == AnimationLayer.WeaponStances.Ready;

	CreationMoves CurrentMoves => IsArmed && ArmedMoves is not null ? ArmedMoves : Moves;
	float AttackSpeed => IsArmed && ArmedMoves is not null && Weapon.Speed > 0 ? Weapon.Speed : 1;
	float CurrentReach => HasWeapon ? Math.Max( Reach, ShootingWeapon is { } shooting ? shooting.Npc.MaxRange * ShootingRange : Weapon.Reach ) : Reach;

	/// <summary>The weapon that it shoots, or null if it has none or doesn't know how to.</summary>
	CreationRangedWeapon ShootingWeapon => HasWeapon && ArmedMoves?.Ranged is not null ? Weapon as CreationRangedWeapon : null;

	protected override void SetupRelationships()
	{
		base.SetupRelationships();
		// Only cowards run from what would attack them.
		if ( Faction == Factions.Citizen && !Cowardly )
		{
			SetRelationship( Factions.Monster, Disposition.Hostile );
			SetRelationship( Factions.Enemy, Disposition.Hostile );
		}
		if ( Skittish )
			SetRelationship( Factions.Player, Disposition.Fearful );
	}

	protected override void OnStart()
	{
		base.OnStart();
		lastYaw = WorldRotation.Yaw();
		if ( Animation.IsValid() )
			Animation.Triggered += OnTriggered;
		if ( !Networking.IsHost )
			return;

		if ( Animation.IsValid() )
			Animation.WeaponStance = AnimationLayer.WeaponStances.Lowered;
		TakeWeapon();
	}

	void TakeWeapon()
	{
		if ( !Weapon.IsValid() || GetComponent<BaseInventoryComponent>( true ) is not { } inventory )
			return;

		// One that comes along with it is in its inventory already, but not in a slot.
		inventory.ManualPumping = true;
		if ( Weapon.Slot >= 0 || inventory.Add( Weapon ) )
			inventory.Switch( Weapon );
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		if ( HasWeapon && Weapon.CanDrop && GetComponent<BaseInventoryComponent>( true ) is { } inventory )
		{
			Weapon.Cancel();
			Weapon.WorldPosition = Weapon.WorldModel.IsValid() ? Weapon.WorldModel.WorldPosition : EyePosition;
			inventory.Drop( Weapon );
		}
		base.OnDeath( e );
	}

	protected override void OnDestroy()
	{
		if ( Animation.IsValid() )
			Animation.Triggered -= OnTriggered;
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		Animate();
	}

	protected override void Think()
	{
		UpdateAttack();

		var target = Cowardly ? null : Senses.FindBestTarget();
		if ( !target.IsValid() )
		{
			if ( sheathes && nextAttack )
				Animation.WeaponStance = AnimationLayer.WeaponStances.Lowered;
			base.Think();
			return;
		}

		sheathes = SheatheDelay;
		Animation.WeaponStance = AnimationLayer.WeaponStances.Ready;
		EndCurrentSchedule();
		Animation.SetLookTarget( target );
		bool isShooting = ShootingWeapon is { IsAttacking: true };
		if ( !isShooting && WorldPosition.Distance( target.WorldPosition ) > CurrentReach )
		{
			if ( nextAttack && nextPath )
			{
				Movement?.MoveTo( target.WorldPosition, CurrentReach * 0.7f, Movement.RunSpeed, target );
				nextPath = PathInterval;
			}
			return;
		}

		Movement?.Stop();
		// It only turns by itself for those that it couldn't look at otherwise.
		if ( ShootingWeapon is not null )
			Face( target );
		if ( isShooting || !nextAttack )
			return;
		if ( ShootingWeapon is not { } shooting )
			Attack( target );
		else if ( IsArmed && IsFacing( target ) && shooting.ShootAt( target ) )
			nextAttack = ShootingInterval;
	}

	/// <summary>How fast it turns to face those it shoots, and how closely it has to.</summary>
	const float FaceSpeed = 8, MaxFaceAngle = 15;

	Vector3 DirectionTo( GameObject target ) => (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;

	void Face( GameObject target )
	{
		if ( DirectionTo( target ) is { IsNearZeroLength: false } direction )
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( direction ), Math.Min( Time.Delta * FaceSpeed, 1 ) );
	}

	bool IsFacing( GameObject target ) => Vector3.GetAngle( WorldRotation.Forward, DirectionTo( target ) ) < MaxFaceAngle;

	/// <summary>Where to aim at someone.</summary>
	internal Vector3 AimPointOf( GameObject target ) => CalculateAimPoint( target );

	/// <summary>
	/// Show what it does with a weapon that shoots, which takes the weapon some time to get ready.
	/// </summary>
	internal void ShowRanged( RangedPose next, float drawTime )
	{
		pose = next;
		if ( ArmedMoves?.Ranged is not { } shown )
			return;
		switch ( next )
		{
			case RangedPose.Draw:
				Play( shown.DrawClip, false, drawTime > 0 ? shown.DrawTime / drawTime : 1 );
				break;
			case RangedPose.Hold:
				Play( shown.HoldClip, true );
				break;
			case RangedPose.Release:
				Play( shown.ReleaseClip, false );
				pose = RangedPose.None;
				attackAnimationEnds = shown.ReleaseDuration;
				break;
		}
	}

	void Attack( GameObject target )
	{
		var attacks = CurrentMoves.Attacks;
		int index = attacks.Count > 0 ? Game.Random.Int( 0, attacks.Count - 1 ) : -1;
		attack = index >= 0 ? attacks[index] : new MeleeAttack { Duration = DefaultAttackTime, Hits = [DefaultAttackTime / 2] };
		victim = target;
		nextHit = 0;
		sinceAttack = 0;
		nextAttack = attack.Duration / AttackSpeed + AttackRecovery;
		Animation.Trigger( $"{AttackTrigger}{index}" );
	}

	void UpdateAttack()
	{
		if ( attack is null )
			return;

		float time = sinceAttack * AttackSpeed;
		for ( ; nextHit < attack.Hits.Count && time >= attack.Hits[nextHit]; nextHit++ )
			Hit( victim, attack.Strength );
		if ( nextHit >= attack.Hits.Count )
			attack = null;
	}

	void Hit( GameObject target, float strength )
	{
		const float Leeway = 1.25f;
		if ( !target.IsValid() || !IsLiveTarget( target ) || WorldPosition.Distance( target.WorldPosition ) > CurrentReach * Leeway )
			return;

		if ( HasWeapon && Weapon is CreationMeleeWeapon melee )
		{
			melee.StrikeFor( this, target, CalculateAimPoint( target ), strength );
			return;
		}

		var damage = new DamageInfo( Damage * strength, GameObject, GameObject ) { Position = CalculateAimPoint( target ), Origin = EyePosition };
		damage.Tags.Add( "melee" );
		target.GetComponent<IDamageable>()?.OnDamage( damage );
	}

	protected override BaseSchedule SelectSchedule()
	{
		Animation.ClearLookTarget();
		var threat = scaredOf.IsValid() && !fearEnds ? scaredOf : Senses.FindNearestVisible( Disposition.Fearful );
		if ( threat.IsValid() )
		{
			var flee = GetSchedule<FleeSchedule>();
			flee.Source = threat;
			return flee;
		}

		if ( Game.Random.Float() < WanderChance )
		{
			var wander = GetSchedule<TurnAndWander>();
			wander.Radius = WanderRadius;
			return wander;
		}
		return GetSchedule<IdleSchedule>();
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		var attacker = e.Instigator;
		if ( !attacker.IsValid() || attacker == GameObject )
			return;

		if ( !Cowardly )
		{
			SetRelationship( attacker, Disposition.Hostile, priority: 10 );
			return;
		}
		scaredOf = attacker;
		fearEnds = FearTime;
		EndCurrentSchedule();
	}

	void OnTriggered( string name )
	{
		var attacks = CurrentMoves.Attacks;
		if ( !name.StartsWith( AttackTrigger ) || !int.TryParse( name[AttackTrigger.Length..], out int index ) || (uint)index >= (uint)attacks.Count )
			return;

		var shown = attacks[index];
		Play( shown.Clip, false, AttackSpeed, shown.Start );
		attackAnimationEnds = shown.Duration / AttackSpeed;
		if ( HasWeapon && Weapon is CreationMeleeWeapon melee )
			melee.ShowSwings( shown );
	}

	void Animate()
	{
		const float Smoothing = 10;

		float yaw = WorldRotation.Yaw();
		if ( Time.Delta > 0 )
			turning = MathX.Lerp( turning, Angles.NormalizeAngle( yaw - lastYaw ) / Time.Delta, Math.Min( Time.Delta * Smoothing, 1 ) );
		lastYaw = yaw;

		if ( !attackAnimationEnds || pose != RangedPose.None || !Animation.IsValid() )
			return;

		float speed = Animation.MoveVelocity.WithZ( 0 ).Length;
		var moves = CurrentMoves;
		var (clip, turnSpeed) = turning > 0 ? (moves.TurnLeft, moves.TurnLeftSpeed) : (moves.TurnRight, moves.TurnRightSpeed);
		float amount = MathF.Abs( turning );
		isTurning = speed < MoveThreshold && clip is { Length: > 0 } && turnSpeed > 0 && amount > (isTurning ? TurnStopThreshold : TurnThreshold);
		if ( isTurning )
			Play( clip, true, Math.Clamp( amount / turnSpeed, MinTurnRate, MaxTurnRate ) );
		else
			Play( speed < MoveThreshold ? moves.Idle : speed < RunThreshold ? moves.Walk : moves.Run, true );
	}

	void Play( string clip, bool looping, float rate = 1, float start = 0 )
	{
		if ( !Renderer.IsValid() || string.IsNullOrEmpty( clip ) )
			return;
		Renderer.PlaybackRate = rate;
		if ( looping && Renderer.Sequence.Name == clip )
			return;
		Renderer.Sequence.Blending = true;
		Renderer.Sequence.Looping = looping;
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Time = start;
	}

	/// <summary>
	/// Goes to somewhere nearby, but not before facing it.
	/// </summary>
	sealed class TurnAndWander : BaseSchedule
	{
		const float LookDistance = 2000, StopDistance = 20;

		public float Radius { get; set; }

		protected override void OnStart()
		{
			var target = Npc.WorldPosition + Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( Radius * 0.3f, Radius );
			target = Npc.Movement?.ProjectPoint( target ) ?? target;

			// It would look back at anything closer once it got there.
			var direction = (target - Npc.WorldPosition).WithZ( 0 ).Normal;
			AddTask( new LookAtTask( Npc.EyePosition + direction * LookDistance ) );
			AddTask( new MoveToTask( target, StopDistance ) );
			AddTask( new WaitTask( Game.Random.Float( 1, 3 ) ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
