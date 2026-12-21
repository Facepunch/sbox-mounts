using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct InsultDialogue( VoiceLine[] Laughs, VoiceLine[] Defiant, string[] Fight );
	[Property] public InsultDialogue InsultReplies { get; set; }
	[Property] public float TalkBeforeFighting { get; set; }
	public readonly record struct ReplyGesture( string Name, float Duration );
	[Property] public ReplyGesture[] LaughGestures { get; set; }
	[Property] public float Confidence { get; set; }
	GameObject insultedBy;
	float insultDuration;

	internal static void HearInsult( GameObject speaker, Ray aim, float duration )
	{
		if ( !Networking.IsHost || !speaker.IsValid() ) return;
		const float range = 1800 * Units.InchesPerUnit;
		foreach ( var pawn in speaker.Scene.GetAllComponents<MountedPawn>() )
		{
			var delta = pawn.WorldPosition - speaker.WorldPosition;
			if ( delta.LengthSquared > range * range ) continue;
			if ( pawn.HuntsSpeaker )
			{
				pawn.HearZombieSpeaker( speaker );
				continue;
			}
			if ( !pawn.CanConverse || pawn.ListeningToRequest || pawn.Health <= 0 || !pawn.Animation.IsGrounded || pawn.Burning.IsValid()
				|| pawn.InsultReplies.Laughs is null || pawn.insultedBy.IsValid() ) continue;
			if ( delta.Normal.Dot( aim.Forward ) <= 0.5f ) continue;
			if ( pawn.Scene.Trace.Ray( aim.Position, pawn.EyePosition ).IgnoreGameObjectHierarchy( speaker )
				.IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
			pawn.EndCurrentSchedule();
			pawn.insultedBy = speaker;
			pawn.insultDuration = duration;
		}
	}

	ReplyTask GestureReply( bool laugh )
	{
		var lines = laugh ? InsultReplies.Laughs : InsultReplies.Defiant;
		if ( lines is not { Length: > 0 } ) return null;
		var line = Game.Random.FromArray( lines );
		var gesture = laugh ? (LaughGestures is { Length: > 0 } clips ? Game.Random.FromArray( clips ) : new ReplyGesture( null, line.Duration ))
			: new ReplyGesture( Game.Random.Int( 0, 1 ) == 0 ? "s_angry" : "s_midfinger", line.Duration );
		return new ReplyTask( line, gesture );
	}

	sealed class InsultSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Animation.SetLookTarget( pawn.insultedBy );
			if ( pawn.HasUsableWeapon )
			{
				AddTask( new AssessTask( pawn.Police ? Game.Random.Float() : 0 ) );
				return;
			}
			bool laugh = pawn.Courage > Game.Random.Float();
			if ( laugh || pawn.Confidence * 2 > Game.Random.Float() )
			{
				AddTask( new WaitTask( pawn.insultDuration ) );
				if ( pawn.GestureReply( laugh ) is { } reply ) AddTask( reply );
			}
			else AddTask( new WatchSpeakerTask( pawn.insultDuration ) );
		}

		protected override void OnEnd()
		{
			((MountedPawn)Npc).insultedBy = null;
			Npc.Animation.ClearLookTarget();
		}

		sealed class WatchSpeakerTask( float duration ) : WaitTask( duration )
		{
			protected override void OnEnd()
			{
				var pawn = (MountedPawn)Npc;
				if ( Status == TaskResult.Success && pawn.insultedBy.IsValid() )
					pawn.observation = pawn.Watch( pawn.insultedBy.WorldPosition, pawn.insultedBy );
			}
		}

		sealed class AssessTask( float delay ) : WaitTask( delay )
		{
			protected override void OnEnd()
			{
				var pawn = (MountedPawn)Npc;
				if ( Status != TaskResult.Success || !IsLiveTarget( pawn.insultedBy ) ) return;
				pawn.opponent = pawn.insultedBy;
				if ( Game.Random.Float() < pawn.TalkBeforeFighting ) pawn.Vocalize( pawn.InsultReplies.Fight );
			}
		}

	}

	sealed class ReplyTask( VoiceLine line, ReplyGesture gesture ) : WaitTask( gesture.Duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( gesture.Name is not null ) pawn.PlayGesture( gesture.Name );
			pawn.PlayVoice( line.Path, false, interrupt: true );
		}

		protected override void OnEnd()
		{
			if ( gesture.Name is not null ) ((MountedPawn)Npc).PlayGesture( "gesture_end" );
		}
	}
}
