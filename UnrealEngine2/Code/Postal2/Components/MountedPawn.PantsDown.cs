using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public VoiceLine[] PantsDownRemarks { get; set; }

	sealed class CommentOnPantsSchedule : BaseSchedule
	{
		public Weapons.Weapon Weapon;
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Weapon.IsValid() || !Weapon.IsActive || Weapon.Holder is not PlayerController;
		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			Npc.Animation.SetLookTarget( Weapon.Holder.GameObject );
			((MountedPawn)Npc).PlayGlance( 2, 1, 0.5f );
			AddTask( new WaitTask( Game.Random.Float() ) );
			AddTask( new CheckPlayerTask( this ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class CheckPlayerTask( CommentOnPantsSchedule schedule ) : BaseTask
		{
			protected override TaskResult OnUpdate()
			{
				if ( schedule.Weapon.Holder is not PlayerController player ) return TaskResult.Success;
				var pawn = (MountedPawn)Npc;
				var offset = pawn.WorldPosition - player.WorldPosition;
				if ( player.EyeTransform.Rotation.Forward.WithZ( 0 ).Normal.Dot( offset.Normal ) > ViewConeDot && pawn.CanWitness( player.GameObject ) )
				{
					var lines = offset.Length < 300 * Units.InchesPerUnit ? pawn.PantsDownRemarks
						: offset.Length < 600 * Units.InchesPerUnit && Game.Random.Float() < pawn.Curiosity ? pawn.Report.Snicker : null;
					if ( lines is { Length: > 0 } )
					{
						schedule.AddTask( new SurprisedLineTask( player.GameObject, Game.Random.FromArray( lines ), gesture: true ) );
						schedule.AddTask( new WaitTask( 1 ) );
					}
				}
				schedule.AddTask( new WaitTask( Game.Random.Float() ) );
				return TaskResult.Success;
			}
		}
	}
}
