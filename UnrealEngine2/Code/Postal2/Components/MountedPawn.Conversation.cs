using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using UnrealEngine2.Postal2.Weapons;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool HuntsSpeaker { get; set; }
	[Property] public bool RefusesDonations { get; set; }
	[Property] public float Rebel { get; set; }
	[Property] public bool PlayerIsEnemy { get; set; }
	[Property] public bool PlayerIsFriend { get; set; }
	public record struct PetitionDialogue( VoiceLine[] Agreement, VoiceLine[] Apology, VoiceLine[] Refusal, VoiceLine[] Bothered );
	[Property] public VoiceLine[] TellOffLines { get; set; }
	[Property] public PetitionDialogue PetitionReplies { get; set; }
	PetitionListener conversation;
	bool ListeningToRequest => conversation.IsValid() && conversation.Speaker.IsValid() && conversation.Speaker.IsActive;

	internal bool HearDonationRequest( GameObject speaker )
	{
		if ( Health <= 0 || ActiveSchedule is GreetingSchedule ) return false;
		if ( HuntsSpeaker )
		{
			HearZombieSpeaker( speaker );
			return false;
		}
		if ( Animal )
		{
			HearAnimalSpeech( speaker, getDown: false );
			return false;
		}
		return CanConverse && Animation.IsGrounded
			&& FindBodyFire( GameObject ) is not { Active: true } && FindBodyFire( speaker ) is not { Active: true };
	}

	void HearAnimalSpeech( GameObject speaker, bool getDown )
	{
		if ( Rearing is { Weekend: true } )
		{
			if ( !PanickingOnFire && !IsCharging && ActiveSchedule is not RearUpSchedule && observation is null )
			{
				EndCurrentSchedule();
				observation = PrepareRearUp( null, Game.Random.Float() <= 0.5f ? Rearing.Gesture : "idle" );
			}
			return;
		}
		if ( Cat.IsValid() )
		{
			if ( getDown )
			{
				if ( ActiveSchedule is WanderSchedule or StandingCatSchedule or InvestigateCatSchedule or RestNearPersonSchedule ) HissOrRunFrom( speaker );
				return;
			}
			if ( ActiveSchedule is RestNearPersonSchedule { Seated: true } )
			{
				Meow();
				return;
			}
			if ( ActiveSchedule is not (WanderSchedule or StandingCatSchedule or InvestigateCatSchedule or RestNearPersonSchedule) || Cat.SitTime <= 0 ) return;
			EndCurrentSchedule();
			var rest = GetSchedule<RestNearPersonSchedule>();
			rest.Speaker = speaker;
			observation = rest;
			Meow();
		}
		else if ( BiteDamage > 0 && ActiveSchedule is WanderSchedule or CompanionSchedule { RespondsToSpeech: true } or IdleDogSchedule
			or ReadyForThrowSchedule { Waiting: true } or WatchPersonSchedule { Staring: true } )
		{
			EndCurrentSchedule();
			observation = WatchPerson( speaker, alerted: true );
		}
	}

	internal void GestureWhileTalking( float rate = 1 ) => PlayTalkingGesture( Game.Random.Int( 0, 2 ), rate );

	internal float AnswerPetition( PetitionAnswer answer )
	{
		if ( answer is PetitionAnswer.Agree or PetitionAnswer.Apologize ) GestureWhileTalking();
		else PlayGesture( Game.Random.Int( 0, 1 ) == 0 ? "s_angry" : "s_midfinger" );
		var (group, choices) = answer switch
		{
			PetitionAnswer.TellOff => ("lGenericAnswer", TellOffLines),
			PetitionAnswer.Agree => ("lSignPetition", PetitionReplies.Agreement),
			PetitionAnswer.Apologize => ("lApologize", PetitionReplies.Apology),
			PetitionAnswer.Refuse => ("lDontSignPetition", PetitionReplies.Refusal),
			PetitionAnswer.Bothered => ("lPetitionBother", PetitionReplies.Bothered),
			_ => (null, null)
		};
		if ( choices is not { Length: > 0 } ) return 0;
		var line = Scene.GetSystem<DialogueVoices>().Next( DialogueClass, group, choices );
		PlayVoice( line.Path, false, interrupt: true );
		return answer == PetitionAnswer.TellOff ? 1 : line.Duration;
	}

	internal void RespondToThreateningRequest( BystanderRequest request )
	{
		if ( !Police ) { Confront( request.Holder.GameObject ); return; }
		EndCurrentSchedule();
		var warning = GetSchedule<PoliceWarningSchedule>();
		warning.Suspect = request.Holder as Component;
		observation = warning;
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
			protected override void OnEnd()
			{
				((MountedPawn)Npc).PlayGesture( "talk_end" );
				Npc.Animation.ClearLookTarget();
			}
		}
	}
}
