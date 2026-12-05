using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct GreetingDialogue( VoiceLine[] Questions, VoiceLine[] Replies, VoiceLine[] FollowUps );
	[Property] public GreetingDialogue Greeting { get; set; }
	[Property] public float Talkative { get; set; }
	MountedPawn passerby, lastPasserby;
	bool startsGreeting;
	TimeUntil nextGreetingCheck;
	MountedPawn nearby;

	bool CanGreet => Health > 0 && Greeting is { Questions.Length: > 0, Replies.Length: > 0, FollowUps.Length: > 0 }
		&& !passerby.IsValid() && ActiveSchedule is WanderSchedule;

	void CheckForPasserby()
	{
		if ( nextGreetingCheck > 0 || !CanGreet ) return;
		nextGreetingCheck = 0.5f;
		const float range = 100 * Units.InchesPerUnit;
		var other = Senses.FindNearestVisible( "npc" )?.GetComponent<MountedPawn>();
		if ( other.IsValid() && WorldPosition.DistanceSquared( other.WorldPosition ) > range * range ) other = null;
		if ( other == nearby ) return;
		nearby = other;
		if ( !other.IsValid() || other == this || !other.CanGreet || other == lastPasserby || other.lastPasserby == this
			|| Game.Random.Float() >= Talkative ) return;

		EndCurrentSchedule();
		other.EndCurrentSchedule();
		passerby = lastPasserby = other;
		other.passerby = other.lastPasserby = this;
		startsGreeting = true;
		other.startsGreeting = false;
	}

	sealed class GreetingSchedule : BaseSchedule
	{
		MountedPawn partner;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !partner.IsValid() || partner.Health <= 0 || partner.passerby != Npc;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			partner = pawn.passerby;
			Npc.Animation.SetLookTarget( partner.GameObject );
			if ( !pawn.startsGreeting )
			{
				AddTask( new ListenForGreetingTask() );
				return;
			}
			AddTask( new GreetingLineTask( pawn, Game.Random.FromArray( pawn.Greeting.Questions ) ) );
			AddTask( new GreetingLineTask( partner, Game.Random.FromArray( partner.Greeting.Replies ) ) );
			AddTask( new GreetingLineTask( pawn, Game.Random.FromArray( pawn.Greeting.FollowUps ) ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.passerby = null;
			if ( partner.IsValid() && partner.passerby == pawn ) partner.passerby = null;
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class ListenForGreetingTask : BaseTask
	{
		protected override TaskResult OnUpdate() => TaskResult.Running;
	}

	sealed class GreetingLineTask( MountedPawn speaker, VoiceLine line ) : WaitTask( line.Duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			speaker.PlayVoice( line.Path, false, interrupt: true );
		}
	}
}
