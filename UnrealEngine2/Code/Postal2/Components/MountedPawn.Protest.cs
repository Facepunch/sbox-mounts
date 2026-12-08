using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public ProtestCrowd Protest { get; set; }
	[Property] public float ProtestSpeed { get; set; }
	int protestPoint;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnProtestingChanged ) )] bool Protesting { get; set; }
	void OnProtestingChanged( bool before, bool after )
	{
		Renderer?.Animation.Parameters.TrySet( "protesting", after ? 1f : 0f );
		if ( SeverableHead is SkinnedModelRenderer face && face.IsValid() )
			face.Animation.Graph = after ? Graph.Load( $"{face.Model.ResourcePath}/yell.ag" ) : null;
	}

	internal void LeaveProtest( GameObject attacker )
	{
		Protest = null;
		if ( Health <= 0 ) return;
		GetComponent<CarriedAccessories>()?.Drop();
		if ( HasViolentWeapon ) opponent = attacker;
		else danger = attacker;
		EndCurrentSchedule();
	}

	sealed class ProtestSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Protesting = true;
			var point = pawn.Protest.Route[pawn.protestPoint];
			AddTask( new MoveToTask( pawn.Protest.WorldTransform.PointToWorld( point.Position ), 80 * Units.InchesPerUnit ) { Speed = pawn.ProtestSpeed * point.Speed } );
		}
		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Protesting = false;
			if ( pawn.Protest.IsValid() ) pawn.protestPoint = (pawn.protestPoint + 1) % pawn.Protest.Route.Length;
		}
	}
}
