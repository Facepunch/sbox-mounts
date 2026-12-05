using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public readonly record struct VoiceLine( string Path, float Duration );
	[Property] public VoiceLine[] Surprised { get; set; }
	GameObject pourer;

	internal void DousedInGas( GameObject source )
	{
		if ( !Networking.IsHost || Health <= 0 || Stationary || SafeDistance <= 0 || !IsLiveTarget( source )
			|| opponent.IsValid() || danger.IsValid() || pourer.IsValid() || ActiveSchedule is EscapeSchedule ) return;
		pourer = source;
		EndCurrentSchedule();
	}

	BaseSchedule SelectGasReaction()
	{
		if ( !pourer.IsValid() ) return null;
		if ( opponent.IsValid() || danger.IsValid() || !IsLiveTarget( pourer ) )
		{
			pourer = null;
			return null;
		}
		var reaction = GetSchedule<GasReactionSchedule>();
		reaction.Source = pourer;
		pourer = null;
		return reaction;
	}

	sealed class GasReactionSchedule : BaseSchedule
	{
		public GameObject Source { get; set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.FarFirearm is not null && pawn.Health >= pawn.FleeBelowHealth ) pawn.opponent = Source;
			else pawn.danger = Source;

			AddTask( new LookAtTask( Source ) );
			if ( pawn.Surprised is not { Length: > 0 } ) return;
			var line = Game.Random.FromArray( pawn.Surprised );
			pawn.PlayVoice( line.Path, false );
			AddTask( new WaitTask( line.Duration ) );
		}

		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Source );
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
