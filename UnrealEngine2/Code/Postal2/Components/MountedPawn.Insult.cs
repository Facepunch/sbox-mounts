using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct InsultDialogue( VoiceLine[] Laughs, VoiceLine[] Defiant, string[] Fight );
	[Property] public InsultDialogue InsultReplies { get; set; }
	[Property] public float TalkBeforeFighting { get; set; }
	[Property] public string[] LaughGestures { get; set; }
	[Property] public float Confidence { get; set; }
	GameObject insultedBy;
	float insultDuration;

	internal static void HearInsult( GameObject speaker, Ray aim, float duration )
	{
		if ( !Networking.IsHost || !speaker.IsValid() ) return;
		const float range = 1800 * Units.InchesPerUnit;
		foreach ( var pawn in speaker.Scene.GetAllComponents<MountedPawn>() )
		{
			if ( !pawn.CanConverse || pawn.Health <= 0
				|| pawn.InsultReplies.Laughs is null || pawn.insultedBy.IsValid() ) continue;
			var delta = pawn.WorldPosition - speaker.WorldPosition;
			if ( delta.LengthSquared > range * range || delta.Normal.Dot( aim.Forward ) <= 0.5f ) continue;
			if ( pawn.Scene.Trace.Ray( aim.Position, pawn.EyePosition ).IgnoreGameObjectHierarchy( speaker )
				.IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
			pawn.EndCurrentSchedule();
			pawn.insultedBy = speaker;
			pawn.insultDuration = duration;
		}
	}

	sealed class InsultSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Animation.SetLookTarget( pawn.insultedBy );
			if ( pawn.FarFirearm is not null )
			{
				AddTask( new AssessTask( pawn.Police ? Game.Random.Float() : 0 ) );
				return;
			}
			AddTask( new WaitTask( pawn.insultDuration ) );
			bool laugh = pawn.Courage > Game.Random.Float();
			if ( laugh || pawn.Confidence * 2 > Game.Random.Float() )
			{
				var lines = laugh ? pawn.InsultReplies.Laughs : pawn.InsultReplies.Defiant;
				if ( lines is { Length: > 0 } )
				{
					var gesture = laugh ? (pawn.LaughGestures is { Length: > 0 } clips ? Game.Random.FromArray( clips ) : null)
						: Game.Random.Int( 0, 1 ) == 0 ? "s_angry" : "s_midfinger";
					AddTask( new ReplyTask( Game.Random.FromArray( lines ), gesture ) );
				}
			}
			else AddTask( new WaitTask( 1 ) );
		}

		protected override void OnEnd()
		{
			((MountedPawn)Npc).insultedBy = null;
			Npc.Animation.ClearLookTarget();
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

		sealed class ReplyTask( VoiceLine line, string gesture ) : WaitTask( line.Duration )
		{
			protected override void OnStart()
			{
				base.OnStart();
				var pawn = (MountedPawn)Npc;
				if ( gesture is not null ) pawn.PlayGesture( gesture );
				pawn.PlayVoice( line.Path, false, interrupt: true );
			}
		}
	}
}