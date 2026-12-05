using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using UnrealEngine2.Postal2.Weapons;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool RefusesDonations { get; set; }
	[Property] public float Rebel { get; set; }
	[Property] public bool PlayerIsFriend { get; set; }
	public record struct PetitionDialogue( VoiceLine[] Agreement, VoiceLine[] Apology, VoiceLine[] Refusal, VoiceLine[] Bothered );
	[Property] public PetitionDialogue PetitionReplies { get; set; }
	PetitionListener conversation;

	internal float AnswerPetition( PetitionAnswer answer )
	{
		var choices = answer switch
		{
			PetitionAnswer.Agree => PetitionReplies.Agreement,
			PetitionAnswer.Apologize => PetitionReplies.Apology,
			PetitionAnswer.Refuse => PetitionReplies.Refusal,
			PetitionAnswer.Bothered => PetitionReplies.Bothered,
			_ => null
		};
		if ( choices is not { Length: > 0 } ) return 0;
		var line = Game.Random.FromArray( choices );
		PlayVoice( line.Path, false );
		return line.Duration;
	}

	internal void Confront( GameObject source )
	{
		opponent = source;
		EndCurrentSchedule();
	}

	internal void FleeFromThreat( GameObject source )
	{
		danger = source;
		Vocalize( Screams );
		EndCurrentSchedule();
	}

	internal void ListenTo( PetitionListener listener )
	{
		conversation = listener;
		EndCurrentSchedule();
	}

	sealed class ConversationSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart() => AddTask( new ListenTask( ((MountedPawn)Npc).conversation ) );

		sealed class ListenTask( PetitionListener listener ) : BaseTask
		{
			protected override void OnStart() => Npc.Animation.SetLookTarget( listener.Speaker.Holder.GameObject );
			protected override TaskResult OnUpdate() => listener.IsValid() && listener.Speaker.IsValid() && listener.Speaker.IsActive
				? TaskResult.Running : TaskResult.Success;
			protected override void OnEnd() => Npc.Animation.ClearLookTarget();
		}
	}
}
