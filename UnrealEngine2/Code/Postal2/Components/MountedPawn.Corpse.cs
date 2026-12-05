using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class DeadBodyMarker : Component
{
	internal float Range { get; set; }
	internal float Interval { get; set; }
	TimeUntil nextNotice;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Interval <= 0 || nextNotice > 0 ) return;
		nextNotice = Interval;
		var center = GameObject.GetBounds().Center;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( center, Range ) ) )
			obj.GetComponentInParent<MountedPawn>()?.NoticeBody( GameObject, center );
	}
}

public sealed partial class MountedPawn
{
	[Property] public float BodyNoticeRadius { get; set; }
	[Property] public float BodyNoticeInterval { get; set; }
	[Property] public VoiceLine[] Carnage { get; set; }
	GameObject lastBody;

	internal void NoticeBody( GameObject body, Vector3 center )
	{
		if ( body == lastBody || Health <= 0 || Carnage is null || FarFirearm is not null || Police || SafeDistance <= 0
			|| ActiveSchedule is not WanderSchedule || observation is not null || danger.IsValid() || opponent.IsValid() ) return;
		if ( Vector3.Dot( WorldRotation.Forward, (center - EyePosition).Normal ) < 0.1f || !HasLineOfSight( body ) ) return;
		var investigate = GetSchedule<InspectBodySchedule>();
		investigate.Body = body;
		lastBody = body;
		EndCurrentSchedule();
		observation = investigate;
	}

	sealed class InspectBodySchedule : BaseSchedule
	{
		public GameObject Body;
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Body.IsValid();

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( !Body.IsValid() ) return;
			var center = Body.GetBounds().Center;
			AddTask( new LookAtTask( center ) );
			AddTask( new WaitTask( 4 * (1 - pawn.Reactivity.Clamp( 0, 1 )) ) );
			if ( pawn.WorldPosition.Distance( center ) > pawn.SafeDistance )
				AddTask( new MoveToTask( center, pawn.SafeDistance ) { Speed = pawn.Movement.WalkSpeed } );
			if ( !pawn.hasVomited && pawn.VomitDuration > 0 && Game.Random.Float() >= pawn.Stomach )
			{
				AddTask( new NauseaTask() );
				AddTask( new VomitTask( pawn.VomitDuration ) );
			}
			else if ( pawn.Carnage.Length > 0 )
				AddTask( new SurprisedLineTask( Body, Game.Random.FromArray( pawn.Carnage ) ) );
			AddTask( new FleeBodyTask( Body ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class FleeBodyTask( GameObject body ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			if ( !body.IsValid() ) return TaskResult.Failed;
			var pawn = (MountedPawn)Npc;
			var escape = pawn.GetSchedule<EscapeSchedule>();
			escape.NoisePosition = body.GetBounds().Center;
			escape.Distance = pawn.WorldPosition.Distance( escape.NoisePosition.Value ) + pawn.SafeDistance;
			pawn.observation = escape;
			return TaskResult.Success;
		}
	}
}
