using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	PowerupPickup rejectedPickup;
	[Property] public bool RecognizesTaintedFood { get; set; }
	[Property] public float DonutLove { get; set; }
	[Property] public VoiceLine[] Hmm { get; set; }
	[Property] public VoiceLine[] AfterEating { get; set; }

	[Property] public VoiceLine[] FoundItem { get; set; }
	[Property] public float Greed { get; set; }

	internal void NoticePickup( PowerupPickup food )
	{
		float desire = food is MoneyPickup ? Greed : DonutLove;
		if ( desire <= 0 || food == rejectedPickup || Health <= 0 || ActiveSchedule is not WanderSchedule || observation is not null
			|| danger.IsValid() || opponent.IsValid() || !CanWitness( food.GameObject ) || Game.Random.Float() >= desire ) return;
		var inspect = GetSchedule<InvestigatePickupSchedule>();
		inspect.Pickup = food;
		EndCurrentSchedule();
		observation = inspect;
	}

	sealed class InvestigatePickupSchedule : BaseSchedule
	{
		public PowerupPickup Pickup;
		bool PickupMissing => !Pickup.IsValid() || Pickup.GameObject.IsDestroyed || Pickup.Inventory.IsValid() || Pickup.GetComponentInParent<MountedPawn>().IsValid();
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel()
		{
			if ( Pickup is null ) return false;
			if ( PickupMissing ) return true;
			if ( !((MountedPawn)Npc).Crouching ) return false;
			var position = Pickup.WorldPosition;
			return Npc.GetComponent<Collider>().GetWorldBounds().ClosestPoint( position ).Distance( position ) > 50 * Units.InchesPerUnit;
		}

		protected override void OnStart()
		{
			if ( PickupMissing )
			{
				ReactToMissingPickup();
				return;
			}
			var pawn = (MountedPawn)Npc;
			AddTask( new LookAtTask( Pickup.GameObject ) );
			float delay = 2 * (1 - pawn.Reactivity.Clamp( 0, 1 ));
			AddTask( new WaitTask( delay ) );
			AddTask( new ExaminePickupTask( pawn, Pickup, delay ) );
			AddTask( new ApproachMovingTargetTask( Pickup.GameObject, 50 * Units.InchesPerUnit ) { Speed = Pickup.RunToDesire ? pawn.Movement.RunSpeed : pawn.Movement.WalkSpeed } );
			AddTask( new CollectPickupTask( this ) );
		}

		public void RejectPickup( MountedPawn pawn )
		{
			pawn.PlayGlance( 2, 1, 1 );
			pawn.rejectedPickup = Pickup;
			Pickup = null;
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
					AddTask( new VomitTask( fleeAfterEating: true ) );
				else if ( pawn.Disgusted is { Length: > 0 } lines )
					AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
				return;
			}

			CelebratePickup( pawn.AfterEating );
		}

		public void DiscardMoney( MountedPawn pawn, MoneyPickup money )
		{
			if ( pawn.Disgusted is { Length: > 0 } lines )
			{
				var line = Game.Random.FromArray( lines );
				AddTask( new VoiceLineTask( line, line.Duration * 1.5f + Game.Random.Float() ) );
			}
			AddTask( new TossMoneyTask( money ) );
			AddTask( new WaitTask( 1 ) );
		}

		public void CelebratePickup( VoiceLine[] lines )
		{
			AddTask( new WaitTask( 0.3f ) );
			if ( lines is { Length: > 0 } ) AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
			AddTask( new WaitTask( Game.Random.Float() ) );
		}

		protected override void OnCancelled() => ReactToMissingPickup();

		void ReactToMissingPickup()
		{
			var pawn = (MountedPawn)Npc;
			pawn.observation = pawn.GetSchedule<MissingPickupSchedule>();
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class MissingPickupSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.GestureWhileTalking();
			if ( pawn.Surprised is { Length: > 0 } )
				AddTask( new VoiceLineTask( Game.Random.FromArray( pawn.Surprised ) ) );
			AddTask( new WaitTask( Game.Random.Float() ) );
		}
	}

	sealed class ExaminePickupTask( MountedPawn pawn, PowerupPickup pickup, float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			if ( !pickup.RunToDesire ) pawn.PlayGlance( 2, 1, 1 );
			if ( pawn.Hmm is { Length: > 0 } ) pawn.PlayVoice( Game.Random.FromArray( pawn.Hmm ).Path, false );
		}

		protected override void OnEnd()
		{
			if ( Status == TaskResult.Success ) pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
		}
	}

	sealed class TossMoneyTask( MoneyPickup money ) : WaitTask( 1 )
	{
		protected override void OnStart()
		{
			base.OnStart();
			((MountedPawn)Npc).GestureWhileTalking();
		}

		protected override void OnEnd()
		{
			if ( Status != TaskResult.Success || !money.IsValid() || money.Inventory?.GameObject != Npc.GameObject ) return;
			money.Inventory.Drop( money );
			if ( money.Inventory.IsValid() ) return;
			var radius = Npc.GetComponent<NavMeshAgent>( true ).Radius;
			var facing = Rotation.FromYaw( Game.Random.Float( 360 ) );
			money.WorldTransform = new( Npc.GetComponent<Collider>().GetWorldBounds().Center + radius * (Vector3.Up + 0.3f * facing.Forward), facing, money.WorldScale );
			if ( money.GetComponent<Rigidbody>() is { } body )
				body.Velocity = Npc.WorldRotation.Forward * Game.Random.Float( 128, 256 ) * Units.InchesPerUnit;
		}
	}

	sealed class CollectPickupTask( InvestigatePickupSchedule schedule ) : BaseTask
	{
		TimeUntil wait;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.Hmm is { Length: > 0 } ) pawn.PlayVoice( Game.Random.FromArray( pawn.Hmm ).Path, false );
			if ( pawn.RecognizesTaintedFood && schedule.Pickup.Tainted )
			{
				schedule.RejectPickup( pawn );
				wait = 0;
				return;
			}
			pawn.SetCrouch( true );
			if ( !schedule.Pickup.RunToDesire )
			{
				pawn.PlayGlance( 2, 1, 1 );
				wait = 0.5f;
			}
		}

		protected override TaskResult OnUpdate()
		{
			if ( wait > 0 ) return TaskResult.Running;
			var food = schedule.Pickup;
			if ( food is null ) return TaskResult.Success;
			if ( food is MoneyPickup money )
			{
				var pawn = (MountedPawn)Npc;
				var items = Npc.GetOrAddComponent<BaseNpcInventory>();
				bool tainted = money.Tainted;
				if ( !items.Add( money ) )
				{
					if ( !money.GameObject.IsDestroyed || items.GetItem<MoneyPickup>() is not { } stack ) return TaskResult.Failed;
					money = stack;
				}
				schedule.Pickup = null;
				if ( tainted ) schedule.DiscardMoney( pawn, money );
				else schedule.CelebratePickup( pawn.FoundItem );
				wait = tainted ? 0 : 0.3f;
				return TaskResult.Running;
			}
			schedule.FinishEating( (MountedPawn)Npc, food.Tainted );
			wait = food.Tainted ? Game.Random.Float() : 0.3f;
			food.GameObject.Destroy();
			schedule.Pickup = null;
			return TaskResult.Running;
		}

		protected override void OnEnd() => ((MountedPawn)Npc).SetCrouch( false );
	}
}
