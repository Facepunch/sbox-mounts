using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float DonutLove { get; set; }
	[Property] public VoiceLine[] Hmm { get; set; }
	[Property] public VoiceLine[] AfterEating { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnCrouchChanged ) )] bool Crouching { get; set; }

	void OnCrouchChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "crouching", after );

	internal void NoticeDonut( FoodPickup food )
	{
		if ( Health <= 0 || ActiveSchedule is not WanderSchedule || observation is not null
			|| danger.IsValid() || opponent.IsValid() || !CanWitness( food.GameObject ) || Game.Random.Float() >= DonutLove ) return;
		var inspect = GetSchedule<InvestigateDonutSchedule>();
		inspect.Food = food;
		EndCurrentSchedule();
		observation = inspect;
	}

	sealed class InvestigateDonutSchedule : BaseSchedule
	{
		public FoodPickup Food;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => Food is not null && (!Food.IsValid() || Food.Inventory.IsValid());

		protected override void OnStart()
		{
			if ( !Food.IsValid() || Food.Inventory.IsValid() ) return;
			var pawn = (MountedPawn)Npc;
			AddTask( new LookAtTask( Food.GameObject ) );
			float delay = 2 * (1 - pawn.Reactivity.Clamp( 0, 1 ));
			AddTask( new WaitTask( delay ) );
			AddTask( new ExamineFoodTask( pawn, delay ) );
			AddTask( new MoveToTask( Food.GameObject, 50 * Units.InchesPerUnit ) { Speed = pawn.Movement.WalkSpeed } );
			AddTask( new EatTask( this ) );
		}

		public void FinishEating( MountedPawn pawn, bool tainted )
		{
			if ( tainted )
			{
				pawn.DonutLove -= 0.05f;
				if ( pawn.VomitDuration > 0 )
				{
					AddTask( new NauseaTask() );
					AddTask( new VomitTask( pawn.VomitDuration ) );
				}
				return;
			}

			AddTask( new WaitTask( 0.3f ) );
			if ( pawn.AfterEating is { Length: > 0 } )
				AddTask( new FoodLineTask( Game.Random.FromArray( pawn.AfterEating ) ) );
		}

		protected override void OnCancelled()
		{
			var pawn = (MountedPawn)Npc;
			pawn.observation = pawn.GetSchedule<MissingFoodSchedule>();
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class MissingFoodSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.GestureWhileTalking();
			if ( pawn.Surprised is { Length: > 0 } )
				AddTask( new FoodLineTask( Game.Random.FromArray( pawn.Surprised ) ) );
			AddTask( new WaitTask( Game.Random.Float() ) );
		}
	}

	sealed class ExamineFoodTask( MountedPawn pawn, float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
			if ( pawn.Hmm is { Length: > 0 } ) pawn.PlayVoice( Game.Random.FromArray( pawn.Hmm ).Path, false );
		}
	}

	sealed class FoodLineTask( VoiceLine line ) : WaitTask( line.Duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			((MountedPawn)Npc).PlayVoice( line.Path, false, interrupt: true );
		}
	}

	sealed class EatTask( InvestigateDonutSchedule schedule ) : BaseTask
	{
		TimeUntil wait;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.Hmm is { Length: > 0 } ) pawn.PlayVoice( Game.Random.FromArray( pawn.Hmm ).Path, false );
			pawn.Crouching = true;
			wait = 0.5f;
		}

		protected override TaskResult OnUpdate()
		{
			if ( wait > 0 ) return TaskResult.Running;
			var food = schedule.Food;
			if ( food is null ) return TaskResult.Success;
			if ( !food.IsValid() || food.Inventory.IsValid() || Npc.GetComponent<Collider>().GetWorldBounds().ClosestPoint( food.WorldPosition ).Distance( food.WorldPosition ) > 50 * Units.InchesPerUnit ) return TaskResult.Failed;
			schedule.FinishEating( (MountedPawn)Npc, food.Tainted );
			wait = food.Tainted ? Game.Random.Float() : 0.3f;
			food.GameObject.Destroy();
			schedule.Food = null;
			return TaskResult.Running;
		}

		protected override void OnEnd() => ((MountedPawn)Npc).Crouching = false;
	}
}
