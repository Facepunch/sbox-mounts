using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct FlashResponse( float PainThreshold, float Fitness, float Enter, float Loop, float Exit, float Pant, VoiceLine[] OutOfBreath );
	[Property] public FlashResponse? Flashbang { get; set; }
	HumanFlashbangSchedule flashReaction;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnFlashStunChanged ) )] bool FlashStunned { get; set; }

	void OnFlashStunChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "flash_stunned", after );

	internal void BlindedByFlashbang( GameObject source )
	{
		if ( Health <= 0 || PanickingOnFire ) return;
		if ( Cat.IsValid() )
		{
			if ( !IsLiveTarget( source ) || danger.IsValid() || ActiveSchedule is EscapeSchedule ) return;
			EndCurrentSchedule();
			danger = source;
		}
		else if ( BiteDamage > 0 )
		{
			EndCurrentSchedule();
			danger = null;
			quarry = IsLiveTarget( source ) && source != GameObject ? source : null;
			observation = GetSchedule<FlashbangRetreatSchedule>();
		}
		else if ( Flashbang is { } response && flashReaction is null )
		{
			EndCurrentSchedule();
			danger = opponent = null;
			flashReaction = GetSchedule<HumanFlashbangSchedule>();
			flashReaction.Thrower = source;
			flashReaction.Panic = Game.Random.Float() > response.PainThreshold;
		}
	}

	sealed class HumanFlashbangSchedule : BaseSchedule
	{
		public GameObject Thrower;
		public bool Panic;
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			var response = pawn.Flashbang.Value;
			pawn.Movement.Stop();
			if ( Panic )
			{
				if ( Game.Random.Float() > pawn.Reactivity ) pawn.TossWeapon();
				else pawn.inventory?.Switch( null, allowHolster: true );
				pawn.Vocalize( pawn.Screams, interrupt: true );
				AddTask( new BlindRunTask( this, 30 - Game.Random.Float( 2 ) - 2 * response.Fitness ) );
			}
			else
			{
				pawn.FlashStunned = true;
				float rest = 4.5f - Game.Random.Float( 2 ) - response.PainThreshold;
				if ( response.Loop > 0 ) rest = System.MathF.Ceiling( rest / response.Loop ) * response.Loop;
				AddTask( new WaitTask( response.Enter + rest ) );
				AddTask( new RecoverSightTask( response.Exit ) );
				AddTask( new AssessThrowerTask( Thrower, false ) );
			}
		}

		public void CatchBreath( float distance )
		{
			var response = ((MountedPawn)Npc).Flashbang.Value;
			if ( response.Pant > 0 )
			{
				var breaths = System.MathF.Max( 1, System.MathF.Ceiling( distance / (3000 * Units.InchesPerUnit * (1 + response.Fitness)) ) );
				for ( int i = 0; i < breaths; i++ )
				{
					var line = response.OutOfBreath is { Length: > 0 } lines ? Game.Random.FromArray( lines ) : default;
					AddTask( new ReplyTask( line, new( "s_pant", response.Pant ) ) );
				}
			}
			AddTask( new AssessThrowerTask( Thrower, true ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.FlashStunned = false;
			pawn.flashReaction = null;
		}
	}

	sealed class BlindRunTask( HumanFlashbangSchedule schedule, float duration ) : WaitTask( duration )
	{
		TimeUntil nextMove;
		float distance;
		Vector3 previous;

		protected override void OnStart()
		{
			base.OnStart();
			previous = Npc.WorldPosition;
		}
		protected override TaskResult OnUpdate()
		{
			distance += (Npc.WorldPosition - previous).WithZ( 0 ).Length;
			previous = Npc.WorldPosition;
			var status = base.OnUpdate();
			if ( status == TaskResult.Success ) schedule.CatchBreath( distance );
			if ( status != TaskResult.Running || nextMove > 0 || Npc.Movement.Status == MovementLayer.MovementStatus.Moving ) return status;
			const float range = 512 * Units.InchesPerUnit;
			if ( Npc.Scene.NavMesh.GetRandomPoint( Npc.WorldPosition, range ) is { } target )
				Npc.Movement.MoveTo( target, 70 * Units.InchesPerUnit, Npc.Movement.RunSpeed );
			nextMove = 0.25f;
			return status;
		}

		protected override void OnEnd() => Npc.Movement.Stop();
	}

	sealed class RecoverSightTask( float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			((MountedPawn)Npc).FlashStunned = false;
		}
	}

	sealed class AssessThrowerTask( GameObject thrower, bool panicked ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			var pawn = (MountedPawn)Npc;
			if ( IsLiveTarget( thrower ) && thrower != pawn.GameObject )
			{
				if ( pawn.HasViolentWeapon ) pawn.opponent = thrower;
				else if ( panicked ) pawn.observation = pawn.Watch( thrower.WorldPosition, thrower );
				else pawn.danger = thrower;
			}
			return TaskResult.Success;
		}
	}

	sealed class FlashbangRetreatSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			dog.PlayVoice( dog.Whimper, false, interrupt: true );
			dog.ScaredRun = 1;
			var direction = Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward;
			var offset = direction * Game.Random.Float( 300, 600 ) * Units.InchesPerUnit;
			var center = dog.GameObject.GetBounds().Center;
			var trace = dog.Scene.Trace.Ray( center, center + offset )
				.IgnoreGameObjectHierarchy( dog.GameObject ).WithoutTags( "trigger" ).Run();
			var destination = dog.WorldPosition + offset * trace.Fraction;
			if ( trace.Hit && dog.GetComponent<NavMeshAgent>() is { } agent )
				destination += trace.Normal.WithZ( 0 ) * (1.3f * agent.Radius);
			if ( dog.Movement.ProjectPoint( destination ) is { } target )
				AddTask( new MoveToTask( target, 70 * Units.InchesPerUnit ) { Speed = dog.Movement.RunSpeed } );
		}

		protected override void OnEnd()
		{
			var dog = (MountedPawn)Npc;
			dog.ScaredRun = 0;
			if ( dog.observation is null && IsLiveTarget( dog.quarry ) )
				dog.observation = dog.GetSchedule<DogAttackSchedule>();
		}
	}
}
