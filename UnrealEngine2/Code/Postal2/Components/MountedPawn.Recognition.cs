using Sandbox;
using System.Linq;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float RecognitionRange { get; set; }
	[Property] public VoiceLine[] RecognitionLines { get; set; }
	[Property] public bool RiotMode { get; set; }
	TimeUntil retryRecognition;

	sealed class RecognizePlayerSchedule : BaseSchedule
	{
		public GameObject Player;
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Npc.Senses.VisibleHostiles.Contains( Player );

		protected override void OnStart()
		{
			Npc.Animation.SetLookTarget( Player );
			AddTask( new RecognizePlayerTask( (MountedPawn)Npc, Player ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class RecognizePlayerTask( MountedPawn pawn, GameObject player ) : BaseTask
	{
		TimeUntil wait;
		int attempts;
		bool recognized;

		protected override TaskResult OnUpdate()
		{
			if ( wait > 0 ) return TaskResult.Running;
			if ( !recognized )
			{
				var weapon = player.GetComponent<BaseInventoryComponent>()?.ActiveItem as Weapons.Weapon;
				bool threatening = weapon is not null && (weapon.Threat.Rank > pawn.ViolenceTolerance
					|| (weapon.Violent && weapon.IsFiring));
				if ( !threatening )
				{
					if ( !pawn.RiotMode && Game.Random.Float() <= 2 * pawn.WorldPosition.Distance( player.WorldPosition ) / pawn.RecognitionRange )
					{
						wait = 1;
						if ( Game.Random.Float() > ++attempts / 10f ) return TaskResult.Running;
						pawn.retryRecognition = 1;
						return TaskResult.Failed;
					}
					if ( pawn.RecognitionLines is { Length: > 0 } lines )
					{
						var line = Game.Random.FromArray( lines );
						pawn.PlayVoice( line.Path, false, interrupt: true );
						recognized = true;
						wait = line.Duration;
						return TaskResult.Running;
					}
				}
			}
			pawn.opponent = player;
			return TaskResult.Success;
		}
	}
}
