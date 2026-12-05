using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float PatFireDuration { get; set; }
	[Property] public bool RunsFromFire { get; set; }
	[Property] public bool ShakesOffFire { get; set; }
	bool PanickingOnFire => Burning.IsValid() && (RunsFromFire || PatFireDuration > 0) && !Stationary;

	void StartFirePanic( GameObject attacker )
	{
		EndCurrentSchedule();
		if ( GetComponent<BaseNpcInventory>() is { ActiveItem: BaseCombatWeapon weapon } items )
		{
			if ( FireScale < 1 ) items.Switch( null, allowHolster: true );
			else
			{
				weapon.WorldPosition = weapon.WorldModel.IsValid() ? weapon.WorldModel.WorldPosition : EyePosition;
				items.Drop( weapon );
			}
		}
		opponent = null;
		if ( attacker == GameObject || !IsLiveTarget( attacker ) ) return;
		if ( FireScale < 1 && FarFirearm is not null ) opponent = attacker;
		else danger = attacker;
	}

	sealed class PatFireTask( float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( !pawn.Burning.IsValid() ) return;
			pawn.Burning.Fading = true;
			pawn.PlayGesture( "s_flames" );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			if ( Status != TaskResult.Success ) pawn.PlayGesture( "gesture_end" );
			var fire = pawn.Burning;
			if ( fire.IsValid() && fire.Fading ) fire.GameObject.Destroy();
		}
	}

	sealed class RunOnFireSchedule : BaseSchedule
	{
		ShakeOffFireTask shake;
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => shake?.Started != true && !((MountedPawn)Npc).PanickingOnFire;
		protected override void OnEnd() => ((MountedPawn)Npc).ScaredRun = 0;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			shake = null;
			bool pat = pawn.PatFireDuration > 0;
			if ( pawn.Renderer.Animation.Parameters.TryGetFloat( "scared_run", out _ ) )
			{
				pawn.ScaredRun = pawn.Animal ? 1 : BurningRun;
				if ( pawn.Animal ) pawn.PlayVoice( pawn.Whimper, false );
			}
			float range = (pat ? 2048 : 512) * Units.InchesPerUnit;
			var offset = new Vector3( Game.Random.Float( -range, range ), Game.Random.Float( -range, range ), 0 );
			if ( Npc.Movement.ProjectPoint( Npc.WorldPosition + (pat ? offset.ClampLength( range ) : offset) ) is { } target )
				AddTask( new MoveToTask( target, (pat ? 140 : 70) * Units.InchesPerUnit ) { Speed = Npc.Movement.RunSpeed } );
			else if ( !pat ) AddTask( new WaitTask( 0.5f ) );
			if ( pat ) AddTask( new PatFireTask( pawn.PatFireDuration ) );
			if ( pawn.ShakesOffFire ) AddTask( shake = new ShakeOffFireTask( pawn.BiteDuration ) );
		}
	}

	sealed class ShakeOffFireTask( float duration ) : WaitTask( duration )
	{
		public bool Started { get; private set; }
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( !pawn.Burning.IsValid() ) return;
			Started = true;
			pawn.ScaredRun = 0;
			pawn.Burning.Cool( 999 );
			pawn.PlayBite();
		}
	}
}
