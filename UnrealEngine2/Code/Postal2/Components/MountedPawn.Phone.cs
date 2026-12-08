using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct PhoneCall( float Chance, VoiceLine Ring, string Beep, float DrawTime, float HangupTime, VoiceLine[] Greetings, VoiceLine[] Replies );
	[Property] public PhoneCall Call { get; set; }
	[Property] public GameObject Phone { get; set; }

	enum PhoneStage { Away, Draw, Answer, Talk, HangUp }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPhoneChanged ) )] int PhonePose { get; set; }

	void OnPhoneChanged( int previous, int current )
	{
		if ( Phone.IsValid() ) Phone.Enabled = (PhoneStage)current is PhoneStage.Draw or PhoneStage.Answer or PhoneStage.Talk;
		Renderer?.Animation.Parameters.TrySet( "cell_phase", (float)current );
	}

	sealed class PhoneCallSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			var call = pawn.Call;
			pawn.Movement.Stop();
			int rings = Game.Random.Int( 2, 4 );
			for ( int i = 0; i < rings; i++ )
				AddTask( new PhoneTask( PhoneStage.Away, call.Ring.Path, call.Ring.Duration * 2 ) );
			AddTask( new PhoneTask( PhoneStage.Draw, null, call.DrawTime ) );
			AddTask( new PhoneTask( PhoneStage.Answer, call.Beep, 1 ) );
			AddTask( new PhoneTask( PhoneStage.Talk, null, 0 ) );
			Respond( "lGreeting", call.Greetings );
			int replies = Game.Random.Int( 3, 6 );
			for ( int i = 0; i < replies; i++ ) Respond( "lCellPhoneTalk", call.Replies );
			AddTask( new PhoneTask( PhoneStage.HangUp, call.Beep, call.HangupTime ) );
		}

		void Respond( string group, VoiceLine[] lines )
		{
			float pause = Game.Random.Float( 1, 3 );
			if ( lines is { Length: > 0 } ) AddTask( new DialogueTask( (MountedPawn)Npc, group, lines, pause ) );
			else AddTask( new WaitTask( Game.Random.Float() + pause ) );
		}

		protected override void OnEnd() => ((MountedPawn)Npc).PhonePose = (int)PhoneStage.Away;
	}

	sealed class PhoneTask( PhoneStage stage, string sound, float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var pawn = (MountedPawn)Npc;
			if ( stage == PhoneStage.Draw ) pawn.GetComponent<BaseInventoryComponent>()?.Switch( null, allowHolster: true );
			pawn.PhonePose = (int)stage;
			if ( sound is not null ) PlaySoundAt( sound, pawn.EyePosition );
		}
	}
}
