using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public readonly record struct VoiceLine( string Path, float Duration );
	[Property] public VoiceLine[] Surprised { get; set; }
	[Property] public VoiceLine[] PhotoReaction { get; set; }
	GameObject startledBy;
	bool flee;
	VoiceLine response;

	internal void DousedInGas( GameObject source )
	{
		if ( Cat.IsValid() ) Splashed( source );
		else Startle( source, Surprised, alwaysFlee: false );
	}

	bool hissBeforeEscape;
	internal void Splashed( GameObject source )
	{
		if ( !Cat.IsValid() || Health <= 0 || !IsLiveTarget( source ) || danger.IsValid() || ActiveSchedule is EscapeSchedule ) return;
		hissBeforeEscape = Cat.HissDuration > 0 && Game.Random.Float() < 0.25f;
		danger = source;
		EndCurrentSchedule();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayHiss()
	{
		Renderer.Animation.Parameters.TryTrigger( "hiss" );
		if ( !Application.IsDedicatedServer && Cat.Hiss is { } sound ) StartVoice( sound, false );
	}

	internal float? ShownChampPhoto( GameObject source ) => Startle( source, PhotoReaction, alwaysFlee: true );

	float? Startle( GameObject source, VoiceLine[] lines, bool alwaysFlee )
	{
		if ( !Networking.IsHost || Health <= 0 || Stationary || SafeDistance <= 0 || !IsLiveTarget( source )
			|| opponent.IsValid() || danger.IsValid() || startledBy.IsValid() || ActiveSchedule is EscapeSchedule ) return null;
		startledBy = source;
		flee = alwaysFlee || FarFirearm is null || Health < FleeBelowHealth;
		response = lines is { Length: > 0 } ? Game.Random.FromArray( lines ) : default;
		EndCurrentSchedule();
		return response.Duration;
	}

	BaseSchedule SelectStartleReaction()
	{
		if ( !startledBy.IsValid() ) return null;
		if ( opponent.IsValid() || danger.IsValid() || !IsLiveTarget( startledBy ) )
		{
			startledBy = null;
			return null;
		}
		var reaction = GetSchedule<StartleReactionSchedule>();
		reaction.Source = startledBy;
		startledBy = null;
		return reaction;
	}

	sealed class StartleReactionSchedule : BaseSchedule
	{
		public GameObject Source { get; set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.flee ) pawn.danger = Source;
			else pawn.opponent = Source;

			AddTask( new LookAtTask( Source ) );
			var line = pawn.response;
			if ( line.Path is null ) return;
			pawn.PlayVoice( line.Path, false );
			AddTask( new WaitTask( line.Duration ) );
		}

		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Source );
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
