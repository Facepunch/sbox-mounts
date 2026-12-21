using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float MarkTime { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnMarkRateChanged ) )] internal float MarkRate { get; set; }

	void OnMarkRateChanged( float before, float after )
	{
		Renderer?.Animation.Parameters.TrySet( "mark_rate", after );
		if ( after == 0 ) GetComponentInChildren<PawnFluidStream>()?.Stop();
	}

	GameObject defeatedBody;

	sealed class MarkBodySchedule : BaseSchedule
	{
		public GameObject Body;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !Body.IsValid();

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			AddTask( new MoveToTask( Body, 70 * Units.InchesPerUnit ) { Speed = dog.Movement.WalkSpeed } );
			AddTask( new MarkGroundTask( dog, Game.Random.Float( 0.5f, 1 ) ) );
		}
	}

	sealed class MarkGroundTask( MountedPawn pawn, float rate, float coverTime = 0 ) : WaitTask( pawn.MarkTime / rate + coverTime )
	{
		protected override void OnStart()
		{
			base.OnStart();
			pawn.MarkRate = rate;
		}

		protected override void OnEnd() => pawn.MarkRate = 0;
	}
}
