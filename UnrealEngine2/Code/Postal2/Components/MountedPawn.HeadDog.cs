using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	sealed class EatZombieHeadSchedule : BaseSchedule
	{
		public ZombieHead Head { get; set; }
		protected override bool ShouldCancel() => !Head.IsValid() || Head.Dissolving || Head.GameObject.Parent != Head.Scene && Head.GameObject.Parent != ((MountedPawn)Npc).Mouth;

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			AddTask( new MoveToTask( Head.GameObject, Reach ) { Speed = dog.Movement.RunSpeed } );
			AddTask( new Bite( Head, dog ) );
		}

		const float Reach = 70 * Units.InchesPerUnit;

		sealed class Bite( ZombieHead head, MountedPawn dog ) : BaseTask
		{
			TimeUntil finished;
			bool holding;
			protected override void OnStart()
			{
				if ( !head.IsValid() || head.Dissolving || head.GameObject.Parent != head.Scene || !dog.Mouth.IsValid() ) return;
				if ( head.GameObject.GetBounds().ClosestPoint( dog.Mouth.WorldPosition ).Distance( dog.Mouth.WorldPosition ) > Reach + dog.GetComponent<NavMeshAgent>( true ).Radius ) return;

				var scale = head.WorldScale;
				head.SetCarried( true );
				head.GameObject.SetParent( dog.Mouth, false );
				head.LocalPosition = Vector3.Zero;
				head.LocalRotation = Rotation.FromPitch( -16000 * (360f / 65536) );
				head.WorldScale = scale;
				dog.PlayGesture( "bite" );
				dog.PlayVoice( dog.BiteSound, false, interrupt: true );
				finished = dog.BiteDuration;
				holding = true;
			}

			protected override TaskResult OnUpdate() => !holding ? TaskResult.Failed : finished > 0 ? TaskResult.Running : TaskResult.Success;
			protected override void OnEnd()
			{
				if ( holding && head.IsValid() ) head.DestroyHead( dog.GameObject );
			}
		}
	}
}
