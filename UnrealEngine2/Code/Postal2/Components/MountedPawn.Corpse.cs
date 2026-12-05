using Sandbox;
using Sandbox.Npcs;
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
	[Property] public float BodyApproachDistance { get; set; }
	GameObject lastBody, searchBody;

	internal void NoticeBody( GameObject body, Vector3 center )
	{
		if ( body == lastBody || Health <= 0 || BodyApproachDistance <= 0 || (!Police && SafeDistance <= 0)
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
			bool armed = pawn.HasViolentWeapon;
			bool armedBystander = armed && !pawn.Police;
			float distance = pawn.BodyApproachDistance;
			if ( armed ) distance = System.MathF.Max( 150 * Units.InchesPerUnit, distance * 0.5f );
			if ( armedBystander ) distance *= 0.5f;
			if ( armedBystander ) pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
			AddTask( new LookAtTask( center ) );
			AddTask( new WaitTask( 4 * (1 - pawn.Reactivity.Clamp( 0, 1 )) ) );
			if ( pawn.WorldPosition.Distance( center ) > distance )
				AddTask( new MoveToTask( center, distance ) { Speed = pawn.Police ? pawn.Movement.RunSpeed : pawn.Movement.WalkSpeed } );
			if ( pawn.Police )
			{
				AddTask( new ContinueSearchTask( Body ) );
				return;
			}
			if ( armedBystander )
			{
				AddTask( new LookAtTask( center ) );
				AddTask( new ConsiderBodyKickTask( Body, pawn.Curiosity ) );
				return;
			}
			if ( !pawn.hasVomited && pawn.VomitDuration > 0 && Game.Random.Float() >= pawn.Stomach )
			{
				AddTask( new NauseaTask() );
				AddTask( new VomitTask( pawn.VomitDuration ) );
			}
			else if ( pawn.Carnage is { Length: > 0 } )
				AddTask( new SurprisedLineTask( Body, Game.Random.FromArray( pawn.Carnage ) ) );
			AddTask( new FleeBodyTask( Body ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class SearchBodySchedule : BaseSchedule
	{
		GameObject body;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !body.IsValid();

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			body = pawn.searchBody;
			pawn.searchBody = null;
			pawn.EquipFirearm( pawn.FarFirearm );
			AddTask( new WaitTask( Game.Random.Float( 0.1f, 1.1f ) ) );
			AddTask( new LookAroundTask( Game.Random.Float( 0.1f, 1.1f ) ) );
			AddTask( new LookAroundTask( Game.Random.Float( 0.1f, 1.1f ) ) );
			if ( pawn.Scene.NavMesh.GetRandomPoint( pawn.WorldPosition, 2048 * Units.InchesPerUnit ) is { } point )
				AddTask( new MoveToTask( point ) { Speed = pawn.Movement.WalkSpeed } );
			AddTask( new ContinueSearchTask( body ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class ContinueSearchTask( GameObject body ) : BaseTask
	{
		protected override TaskResult OnUpdate()
		{
			((MountedPawn)Npc).searchBody = body;
			return TaskResult.Success;
		}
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
