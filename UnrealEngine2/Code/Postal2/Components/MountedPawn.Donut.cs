using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	FoodPickup rejectedFood;
	[Property] public bool RecognizesTaintedFood { get; set; }
	[Property] public float DonutLove { get; set; }
	[Property] public VoiceLine[] Hmm { get; set; }
	[Property] public VoiceLine[] AfterEating { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnCrouchChanged ) )] bool Crouching { get; set; }

	void OnCrouchChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "crouching", after );

	internal void NoticeDonut( FoodPickup food )
	{
		if ( food == rejectedFood || Health <= 0 || ActiveSchedule is not WanderSchedule || observation is not null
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
		protected override bool ShouldCancel()
		{
			if ( Food is null ) return false;
			if ( !Food.IsValid() || Food.Inventory.IsValid() ) return true;
			if ( !((MountedPawn)Npc).Crouching ) return false;
			var position = Food.WorldPosition;
			return Npc.GetComponent<Collider>().GetWorldBounds().ClosestPoint( position ).Distance( position ) > 50 * Units.InchesPerUnit;
		}

		protected override void OnStart()
		{
			if ( !Food.IsValid() || Food.Inventory.IsValid() )
			{
				ReactToMissingFood();
				return;
			}
			var pawn = (MountedPawn)Npc;
			AddTask( new LookAtTask( Food.GameObject ) );
			float delay = 2 * (1 - pawn.Reactivity.Clamp( 0, 1 ));
			AddTask( new WaitTask( delay ) );
			AddTask( new ExamineFoodTask( pawn, delay ) );
			AddTask( new MoveToTask( Food.GameObject, 50 * Units.InchesPerUnit ) { Speed = pawn.Movement.WalkSpeed } );
			AddTask( new EatTask( this ) );
		}

		public void RejectFood( MountedPawn pawn )
		{
			pawn.rejectedFood = Food;
			Food = null;
			if ( pawn.Surprised is { Length: > 0 } lines )
			{
				var line = Game.Random.FromArray( lines );
				pawn.PlayVoice( line.Path, false, interrupt: true );
				AddTask( new WaitTask( line.Duration * 0.5f ) );
			}
			if ( pawn.BodyKickDuration > 0 ) AddTask( new KickTask( pawn.BodyKickDuration, false ) );
		}

		public void FinishEating( MountedPawn pawn, bool tainted )
		{
			if ( tainted )
			{
				pawn.DonutLove -= 0.05f;
				if ( pawn.VomitDuration > 0 )
					AddTask( new VomitTask() );
				else if ( pawn.Disgusted is { Length: > 0 } lines )
					AddTask( new FoodLineTask( Game.Random.FromArray( lines ) ) );
				return;
			}

			AddTask( new WaitTask( 0.3f ) );
			if ( pawn.AfterEating is { Length: > 0 } )
				AddTask( new FoodLineTask( Game.Random.FromArray( pawn.AfterEating ) ) );
		}

		protected override void OnCancelled() => ReactToMissingFood();

		void ReactToMissingFood()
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
			if ( pawn.Hmm is { Length: > 0 } ) pawn.PlayVoice( Game.Random.FromArray( pawn.Hmm ).Path, false );
		}

		protected override void OnEnd()
		{
			if ( Status == TaskResult.Success ) pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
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
			if ( pawn.RecognizesTaintedFood && schedule.Food.Tainted )
			{
				schedule.RejectFood( pawn );
				wait = 0;
				return;
			}
			pawn.Crouching = true;
			wait = 0.5f;
		}

		protected override TaskResult OnUpdate()
		{
			if ( wait > 0 ) return TaskResult.Running;
			var food = schedule.Food;
			if ( food is null ) return TaskResult.Success;
			schedule.FinishEating( (MountedPawn)Npc, food.Tainted );
			wait = food.Tainted ? Game.Random.Float() : 0.3f;
			food.GameObject.Destroy();
			schedule.Food = null;
			return TaskResult.Running;
		}

		protected override void OnEnd() => ((MountedPawn)Npc).Crouching = false;
	}
}
