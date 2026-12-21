using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct GreetingDialogue( VoiceLine[] Questions, VoiceLine[] Replies, VoiceLine[] FollowUps );
	public record struct HotGreetingDialogue( VoiceLine[] Openers, VoiceLine[] Questions, VoiceLine[] Rejections );
	[Property] public HotGreetingDialogue HotGreeting { get; set; }
	[Property] public bool Female { get; set; }
	[Property] public bool Gay { get; set; }
	[Property] public GreetingDialogue Greeting { get; set; }
	[Property] public GreetingDialogue SmallTalk { get; set; }
	[Property] public float Talkative { get; set; }
	[Property] public string DialogueClass { get; set; }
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
				if ( pawn.FindStepDestination( goal ) is { } point )
					AddTask( new MoveToTask( point ) { Speed = pawn.Movement.WalkSpeed } );
			}
			AddTask( new LookAtTask( partner.GameObject ) );
			if ( (pawn.Gay ^ (pawn.Female != partner.Female)) && pawn.HotGreeting is { Openers.Length: > 0, Questions.Length: > 0 }
				&& partner.HotGreeting.Rejections is { Length: > 0 } && Game.Random.Float() < 0.5f )
			{
				AddTask( new GreetingLineTask( pawn, "lHotGreeting", pawn.HotGreeting.Openers ) );
				AddTask( new GreetingLineTask( pawn, "lHotGreetingQuestions", pawn.HotGreeting.Questions ) );
				if ( Game.Random.Float() < 0.5f ) AddTask( new KissTask( pawn, partner ) );
				else
				{
					AddTask( new GreetingLineTask( partner, "lRespondToHotGreeting", partner.HotGreeting.Rejections ) );
					return;
				}
			}
			else AddExchange( pawn, pawn.Greeting, partner.Greeting );
			if ( Game.Random.Float() < 0.5f || pawn.SmallTalk is not { Questions.Length: > 0, FollowUps.Length: > 0 }
				|| partner.SmallTalk.Replies is not { Length: > 0 } ) return;

			int rounds = Game.Random.Int( 1, 3 );
			for ( int i = 0; i < rounds; i++ )
				AddExchange( pawn, pawn.SmallTalk, partner.SmallTalk, Game.Random.Float(), partner );
		}

		void AddExchange( MountedPawn pawn, GreetingDialogue opener, GreetingDialogue listener, float pause = 0, MountedPawn distractedListener = null )
		{
			bool smallTalk = distractedListener.IsValid();
			AddTask( new GreetingLineTask( pawn, smallTalk ? "lGenericQuestion" : "lGreetingQuestions", opener.Questions, distractedListener: distractedListener ) );
			AddTask( new GreetingLineTask( partner, smallTalk ? "lGenericAnswer" : "lRespondToGreeting", listener.Replies ) );
			AddTask( new GreetingLineTask( pawn, smallTalk ? "lGenericFollowup" : "lRespondToGreetingResponse", opener.FollowUps, pause ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.PlayGesture( "talk_end" );
			pawn.passerby = null;
			if ( partner.IsValid() && partner.passerby == pawn )
			{
				pawn.lastPasserby = partner;
				partner.lastPasserby = pawn;
				partner.passerby = null;
			}
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class KissTask( MountedPawn speaker, MountedPawn listener ) : WaitTask( 2 )
	{
		protected override void OnStart()
		{
			base.OnStart();
			speaker.PlayGesture( "kiss2" );
			listener.PlayGesture( "kiss2" );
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

	void Glance( int direction ) => PlayGlance( direction, Game.Random.Float( 2f / 3, 1 ), Game.Random.Float( 0.3f, 0.8f ) );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayGlance( int direction, float rate, float weight )
	{
		var parameters = Renderer.Animation.Parameters;
		if ( !parameters.TrySet( "glance_direction", (float)direction ) ) return;
		parameters.TrySet( "glance_rate", rate );
		parameters.TrySet( "glance_weight", weight );
		parameters.TryTrigger( "glance" );
	}

	class DialogueTask( MountedPawn speaker, string group, VoiceLine[] lines, float pause ) : BaseTask
	{
		TimeUntil finished;

		protected override void OnStart()
		{
			var line = speaker.Scene.GetSystem<DialogueVoices>().Next( speaker.DialogueClass, group, lines );
			finished = line.Duration + Game.Random.Float() + pause;
			Animate( speaker, line.Duration );
			speaker.PlayVoice( line.Path, false, interrupt: true );
		}

		protected virtual void Animate( MountedPawn pawn, float duration ) { }
		protected override TaskResult OnUpdate() => finished ? TaskResult.Success : TaskResult.Running;
	}

	sealed class GreetingLineTask( MountedPawn speaker, string group, VoiceLine[] lines, float pause = 0, MountedPawn distractedListener = null ) : DialogueTask( speaker, group, lines, pause )
	{
		protected override void Animate( MountedPawn pawn, float duration )
		{
			if ( distractedListener.IsValid() && Game.Random.Float() < 0.3f )
				distractedListener.Glance( Game.Random.Int( 0, 2 ) );
			float rate = duration <= 1 ? 2 - duration : System.MathF.Max( 0.5f, 1 - duration / 20 );
			pawn.GestureWhileTalking( rate );
		}
	}
}

// NPCs with the same dialogue class share the last spoken entry in each group.
internal sealed class DialogueVoices( Scene scene ) : GameObjectSystem<DialogueVoices>( scene )
{
	readonly System.Collections.Generic.Dictionary<(string Dialogue, string Group), int> previous = new();

	internal MountedPawn.VoiceLine Next( string dialogue, string group, MountedPawn.VoiceLine[] lines )
	{
		if ( lines.Length == 1 ) return lines[0];
		var key = (dialogue, group);
		previous.TryGetValue( key, out int last );
		int index = (last + Game.Random.Int( 1, lines.Length - 1 )) % lines.Length;
		previous[key] = index;
		return lines[index];
	}
}
