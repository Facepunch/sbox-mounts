using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace CreationEngine;

/// <summary>
/// An actor that wanders about, and either fights up close with its bare hands or runs away.
/// </summary>
[Title( "Creation Engine NPC" )]
[Category( "Creation Engine" )]
public sealed class CreationNpc : BaseNpc
{
	const string AttackTrigger = "attack";
	const float FearTime = 6, WanderChance = 0.3f, WanderRadius = 250;
	const float AttackRecovery = 0.4f, DefaultAttackTime = 1;
	const float MoveThreshold = 10;

	/// <summary>In degrees a second.</summary>
	const float TurnThreshold = 25, TurnStopThreshold = 8;
	const float MinTurnRate = 0.5f, MaxTurnRate = 2.5f;

	/// <summary>Agents start over whenever they're told where to go.</summary>
	const float PathInterval = 0.4f;

	/// <summary>How far through an attack it hits. The game has this in its behaviors.</summary>
	const float HitTime = 0.4f;

	[Property] public bool Cowardly { get; set; }

	/// <summary>Keeps away from people.</summary>
	[Property] public bool Skittish { get; set; }

	[Property] public float Damage { get; set; } = 5;
	[Property] public float Reach { get; set; } = 50;
	[Property] public string IdleClip { get; set; }
	[Property] public string WalkClip { get; set; }
	[Property] public string RunClip { get; set; }

	/// <summary>How fast it goes before it's running.</summary>
	[Property] public float RunThreshold { get; set; }

	[Property] public string TurnLeftClip { get; set; }
	[Property] public string TurnRightClip { get; set; }

	/// <summary>How fast each turn is as it was animated.</summary>
	[Property] public float TurnLeftSpeed { get; set; }
	[Property] public float TurnRightSpeed { get; set; }

	[Property] public List<string> AttackClips { get; set; } = [];

	/// <summary>How long each attack takes.</summary>
	[Property] public List<float> AttackTimes { get; set; } = [];

	GameObject scaredOf, victim;
	float lastYaw, turning;
	bool isTurning;
	TimeUntil fearEnds, nextAttack, nextPath, hits, attackAnimationEnds;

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
		if ( victim.IsValid() && hits )
			Hit();

		var target = Cowardly ? null : Senses.FindBestTarget();
		if ( !target.IsValid() )
		{
			base.Think();
			return;
		}

		EndCurrentSchedule();
		Animation.SetLookTarget( target );
		if ( WorldPosition.Distance( target.WorldPosition ) > Reach )
		{
			if ( nextAttack && nextPath )
			{
				Movement?.MoveTo( target.WorldPosition, Reach * 0.7f, Movement.RunSpeed, target );
				nextPath = PathInterval;
			}
			return;
		}

		Movement?.Stop();
		if ( nextAttack )
			Attack( target );
	}

	void Attack( GameObject target )
	{
		int clip = AttackClips.Count > 0 ? Game.Random.Int( 0, AttackClips.Count - 1 ) : -1;
		float duration = AttackTime( clip );
		victim = target;
		hits = duration * HitTime;
		nextAttack = duration + AttackRecovery;
		Animation.Trigger( $"{AttackTrigger}{clip}" );
	}

	void Hit()
	{
		const float Leeway = 1.25f;
		var target = victim;
		victim = null;
		if ( !IsLiveTarget( target ) || WorldPosition.Distance( target.WorldPosition ) > Reach * Leeway )
			return;

		var damage = new DamageInfo( Damage, GameObject, GameObject ) { Position = CalculateAimPoint( target ), Origin = EyePosition };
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

	float AttackTime( int index ) => (uint)index < (uint)AttackTimes.Count && AttackTimes[index] > 0 ? AttackTimes[index] : DefaultAttackTime;

	void OnTriggered( string name )
	{
		if ( !name.StartsWith( AttackTrigger ) || !int.TryParse( name[AttackTrigger.Length..], out int index ) || (uint)index >= (uint)AttackClips.Count )
			return;
		Play( AttackClips[index], false );
		attackAnimationEnds = AttackTime( index );
	}

	void Animate()
	{
		const float Smoothing = 10;

		float yaw = WorldRotation.Yaw();
		if ( Time.Delta > 0 )
			turning = MathX.Lerp( turning, Angles.NormalizeAngle( yaw - lastYaw ) / Time.Delta, Math.Min( Time.Delta * Smoothing, 1 ) );
		lastYaw = yaw;

		if ( !attackAnimationEnds || !Animation.IsValid() )
			return;

		float speed = Animation.MoveVelocity.WithZ( 0 ).Length;
		var (clip, turnSpeed) = turning > 0 ? (TurnLeftClip, TurnLeftSpeed) : (TurnRightClip, TurnRightSpeed);
		float amount = MathF.Abs( turning );
		isTurning = speed < MoveThreshold && clip is { Length: > 0 } && turnSpeed > 0 && amount > (isTurning ? TurnStopThreshold : TurnThreshold);
		if ( isTurning )
			Play( clip, true, Math.Clamp( amount / turnSpeed, MinTurnRate, MaxTurnRate ) );
		else
			Play( speed < MoveThreshold ? IdleClip : speed < RunThreshold ? WalkClip : RunClip, true );
	}

	void Play( string clip, bool looping, float rate = 1 )
	{
		if ( !Renderer.IsValid() || string.IsNullOrEmpty( clip ) )
			return;
		Renderer.PlaybackRate = rate;
		if ( looping && Renderer.Sequence.Name == clip )
			return;
		Renderer.Sequence.Blending = true;
		Renderer.Sequence.Looping = looping;
		Renderer.Sequence.Name = clip;
		Renderer.Sequence.Time = 0;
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
