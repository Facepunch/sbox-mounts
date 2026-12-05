using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct GreetingDialogue( VoiceLine[] Questions, VoiceLine[] Replies, VoiceLine[] FollowUps );
	[Property] public GreetingDialogue Greeting { get; set; }
	[Property] public GreetingDialogue SmallTalk { get; set; }
	[Property] public float Talkative { get; set; }
	MountedPawn passerby, lastPasserby;
	bool startsGreeting;
	TimeUntil nextGreetingCheck;
	MountedPawn nearby;

	bool CanGreet => Health > 0 && !passerby.IsValid() && ActiveSchedule is WanderSchedule;

	void CheckForPasserby()
	{
		if ( nextGreetingCheck > 0 || !CanGreet || Greeting is not { Questions.Length: > 0, FollowUps.Length: > 0 } ) return;
		nextGreetingCheck = 0.5f;
		const float range = 100 * Units.InchesPerUnit;
		MountedPawn other = null;
		float nearest = range * range;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, range ) ) )
		{
			var candidate = obj.GetComponentInParent<MountedPawn>();
			if ( !candidate.IsValid() || candidate == this || candidate == lastPasserby
				|| candidate.lastPasserby == this || !candidate.CanGreet || candidate.Greeting.Replies is not { Length: > 0 } ) continue;
			var distance = WorldPosition.DistanceSquared( candidate.WorldPosition );
			if ( distance >= nearest || ConcernedAboutWeapon( candidate.GetComponent<BaseInventoryComponent>()?.ActiveItem as Weapons.Weapon )
				|| !CanWitness( candidate.GameObject ) ) continue;
			other = candidate;
			nearest = distance;
		}
		if ( other == nearby ) return;
		nearby = other;
		if ( !other.IsValid() || Game.Random.Float() >= Talkative ) return;

		EndCurrentSchedule();
		other.EndCurrentSchedule();
		passerby = other;
		other.passerby = this;
		startsGreeting = true;
		other.startsGreeting = false;
	}

	sealed class GreetingSchedule : BaseSchedule
	{
		const float TalkingDistance = 200 * Units.InchesPerUnit;
		MountedPawn partner;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !partner.IsValid() || partner.Health <= 0 || partner.passerby != Npc
			|| Npc.WorldPosition.DistanceSquared( partner.WorldPosition ) > TalkingDistance * TalkingDistance;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			partner = pawn.passerby;

			if ( !pawn.startsGreeting )
			{
				Npc.Animation.SetLookTarget( partner.GameObject );
				AddTask( new ListenForGreetingTask() );
				return;
			}
			const float step = 50 * Units.InchesPerUnit;
			if ( pawn.WorldPosition.Distance( partner.WorldPosition ) <= 2 * step )
			{
				var facing = pawn.WorldRotation.Forward;
				var goal = pawn.WorldPosition - new Vector3( facing.x * Game.Random.Float( step, 2 * step ),
					facing.y * Game.Random.Float( step, 2 * step ), 0 );
				if ( pawn.Scene.NavMesh.GetClosestPoint( goal, pawn.GetComponent<NavMeshAgent>().Radius ) is { } point )
					AddTask( new MoveToTask( point ) { Speed = pawn.Movement.WalkSpeed } );
			}
			AddTask( new LookAtTask( partner.GameObject ) );
			AddExchange( pawn, pawn.Greeting, partner.Greeting );
			if ( Game.Random.Float() < 0.5f || pawn.SmallTalk is not { Questions.Length: > 0, FollowUps.Length: > 0 }
				|| partner.SmallTalk.Replies is not { Length: > 0 } ) return;

			int rounds = Game.Random.Int( 1, 3 );
			for ( int i = 0; i < rounds; i++ )
				AddExchange( pawn, pawn.SmallTalk, partner.SmallTalk, Game.Random.Float() );
		}

		void AddExchange( MountedPawn pawn, GreetingDialogue opener, GreetingDialogue listener, float pause = 0 )
		{
			AddTask( new GreetingLineTask( pawn, Game.Random.FromArray( opener.Questions ) ) );
			AddTask( new GreetingLineTask( partner, Game.Random.FromArray( listener.Replies ) ) );
			AddTask( new GreetingLineTask( pawn, Game.Random.FromArray( opener.FollowUps ), pause ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.PlayGesture( "talk_end" );
			pawn.passerby = null;
			if ( partner.IsValid() && partner.passerby == pawn ) partner.passerby = null;
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class ListenForGreetingTask : BaseTask
	{
		protected override TaskResult OnUpdate() => TaskResult.Running;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayTalkingGesture( int style, float rate )
	{
		var parameters = Renderer.Animation.Parameters;
		if ( !parameters.TrySet( "talk_style", (float)style ) ) return;
		parameters.TrySet( "talk_rate", rate );
		parameters.TryTrigger( "talk" );
	}

	sealed class GreetingLineTask( MountedPawn speaker, VoiceLine line, float pause = 0 ) : WaitTask( line.Duration + Game.Random.Float() + pause )
	{
		protected override void OnStart()
		{
			base.OnStart();
			float rate = line.Duration <= 1 ? 2 - line.Duration : System.MathF.Max( 0.5f, 1 - line.Duration / 20 );
			speaker.lastPasserby = speaker.passerby;
			speaker.passerby.lastPasserby = speaker;
			speaker.GestureWhileTalking( rate );
			speaker.PlayVoice( line.Path, false, interrupt: true );
		}
	}
}
