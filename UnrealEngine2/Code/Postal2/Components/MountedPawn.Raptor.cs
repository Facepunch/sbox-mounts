using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	internal const float RaptorGestureSpeed = 2.5f;
	internal const float RaptorPounceSpeed = 3;
	public record struct JumpAttack( float Speed, string[] Takeoff, string[] Landing, GameObject LandingEffect );
	[Property] public JumpAttack RaptorJump { get; set; }
	public record struct RaptorAttack( int Damage, float ContactTime, float Duration );
	[Property] public RaptorAttack RaptorBite { get; set; }
	[Property] public string[] RaptorBiteSounds { get; set; }
	[Property] public RaptorAttack RaptorPounce { get; set; }
	[Property] public float RaptorRoarTime { get; set; }

	sealed class RaptorStrikeTask( GameObject target, RaptorAttack attack, bool pounce ) : WaitTask( attack.Duration )
	{
		TimeUntil? contact;

		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( pounce )
			{
				var destination = target.WorldPosition + GetVelocity( target ) * 0.555556f;
				pawn.Movement.MoveTo( destination, 0, pawn.Movement.RunSpeed * 1.25f, target );
			}
			else pawn.Movement.Stop();
			pawn.PlayGesture( pounce ? "raptor_pounce" : "raptor_bite" );
			pawn.Vocalize( pounce ? pawn.PounceSounds : pawn.RaptorBiteSounds, interrupt: true );
			contact = attack.ContactTime;
		}

		protected override TaskResult OnUpdate()
		{
			if ( contact <= 0 )
			{
				contact = null;
				((MountedPawn)Npc).RaptorImpact( attack.Damage );
			}
			return base.OnUpdate();
		}

		protected override void OnEnd() => Npc.Movement.Stop();
	}

	void RaptorImpact( int amount, bool landing = false )
	{
		foreach ( var actor in Scene.FindInPhysics( new Sphere( CollisionCenter, 250 * Units.InchesPerUnit ) ) )
		{
			if ( actor == GameObject || (!landing && (actor == Hero || SameGang( actor.GetComponent<MountedPawn>() )))
				|| (actor.GetComponent<BaseNpc>() is not { Health: > 0 } && !actor.GetComponent<PlayerController>().IsValid())
				|| actor.GetComponent<IDamageable>() is not { } victim ) continue;
			var offset = actor.WorldPosition - WorldPosition;
			if ( (!landing && WorldRotation.Forward.Dot( offset.WithZ( 0 ).Normal ) <= 0.5f) || !HasLineOfSight( actor ) ) continue;
			var damage = new DamageInfo( amount, GameObject, GameObject ) { Origin = CollisionCenter, Position = actor.GetBounds().Center,
				Impulse = (offset.Normal + Vector3.Random.Normal) * (1250000 * Units.InchesPerUnit * 0.01f) };
			damage.Tags.Add( "melee" );
			damage.Tags.Add( "animal_attack" );
			victim.OnDamage( damage );
			AlertAnimalAttackWitnesses( actor );
		}
	}

	sealed class JumpTowardPreyTask( GameObject target, RaptorApproachSchedule approach ) : BaseTask
	{
		public bool Jumped { get; private set; }
		public bool InFlight { get; private set; }

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			var delta = target.WorldPosition - pawn.WorldPosition;
			float speed = pawn.RaptorJump.Speed;
			float gravity = -pawn.Scene.PhysicsWorld.Gravity.z * pawn.GetComponent<Rigidbody>().GravityScale;
			if ( pawn.IsAirborne || speed <= 0 || gravity <= 0 || System.MathF.Abs( delta.z ) < 100 * Units.InchesPerUnit || !pawn.HasLineOfSight( target ) ) return;
			// Reach the target on the descending side of the authored jump.
			float discriminant = speed * speed - 2 * gravity * delta.z;
			if ( discriminant < 0 ) return;
			float time = (speed + System.MathF.Sqrt( discriminant )) / gravity;
			var horizontal = delta.WithZ( 0 ) / time;
			if ( horizontal.Length > pawn.Movement.RunSpeed ) return;
			pawn.Movement.Stop();
			pawn.Launch( horizontal.WithZ( speed ) );
			pawn.PlayGesture( "raptor_jump" );
			pawn.Vocalize( pawn.RaptorJump.Takeoff, interrupt: true );
			Jumped = InFlight = true;
		}

		protected override TaskResult OnUpdate()
		{
			if ( !Jumped )
			{
				approach.ApproachForPounce();
				return TaskResult.Success;
			}
			if ( Npc.IsAirborne ) return TaskResult.Running;
			InFlight = false;
			var pawn = (MountedPawn)Npc;
			pawn.RaptorImpact( pawn.RaptorPounce.Damage, landing: true );
			pawn.Vocalize( pawn.RaptorJump.Landing, interrupt: true );
			if ( pawn.RaptorJump.LandingEffect.IsValid() ) pawn.PlayLandingEffect( pawn.CollisionCenter, pawn.WorldRotation );
			if ( !IsLiveTarget( target ) ) return TaskResult.Failed;
			approach.RunAfterLanding();
			return TaskResult.Success;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayLandingEffect( Vector3 position, Rotation rotation )
	{
		if ( !Application.IsDedicatedServer ) RaptorJump.LandingEffect?.Clone( position, rotation );
	}

	sealed class RaptorApproachSchedule : BaseSchedule
	{
		public GameObject Target;
		JumpTowardPreyTask jump;
		public override int Priority => SchedulePriorities.Combat;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Animation.SetLookTarget( Target );
			if ( pawn.opponent != Target )
			{
				pawn.opponent = Target;
				pawn.Movement.Stop();
				pawn.PlayGesture( "raptor_roar" );
				AddTask( new WaitTask( pawn.RaptorRoarTime ) );
			}
			jump = new( Target, this );
			AddTask( jump );
		}

		public void RunAfterLanding()
		{
			var towards = (Target.WorldPosition - Npc.WorldPosition).Normal;
			var destination = Npc.WorldPosition + towards * (400 * Units.InchesPerUnit);
			AddTask( new RunPastPreyTask( destination, this ) { Speed = Npc.Movement.RunSpeed, FaceTarget = Target } );
		}

		sealed class RunPastPreyTask( Vector3 destination, RaptorApproachSchedule approach ) : MoveToTask( destination )
		{
			protected override TaskResult OnUpdate()
			{
				var pawn = (MountedPawn)Npc;
				var targetBody = approach.Target.GetComponent<Rigidbody>()?.PhysicsBody;
				if ( pawn.RaptorBite.Damage > 0 && targetBody.IsValid() && pawn.GetComponent<Rigidbody>().PhysicsBody.CheckOverlap( targetBody ) )
				{
					approach.AddTask( new RaptorStrikeTask( approach.Target, pawn.RaptorBite, false ) );
					return TaskResult.Success;
				}
				return base.OnUpdate();
			}
		}

		public void ApproachForPounce()
		{
			var pawn = (MountedPawn)Npc;
			var distance = Game.Random.Float( 100, 300 ) * Units.InchesPerUnit;
			AddTask( new MoveToTask( Target, distance ) { Speed = pawn.Movement.RunSpeed, FaceTarget = Target } );
			if ( pawn.RaptorPounce.Damage > 0 ) AddTask( new RaptorStrikeTask( Target, pawn.RaptorPounce, true ) );
		}

		protected override bool ShouldCancel() => jump?.InFlight != true && (!IsLiveTarget( Target ) || Target.GetComponent<BaseNpc>() is { Health: <= 0 });
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
