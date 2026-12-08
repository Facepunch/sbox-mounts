using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class DeadBodyMarker : Component
{
	internal GameObject Kicker { get; set; }
	internal float Range { get; set; }
	internal float Interval { get; set; }
	TimeUntil nextNotice;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Interval <= 0 || nextNotice > 0 ) return;
		nextNotice = Interval;
		NotifyWitnesses( GameObject, GameObject.GetBounds().Center, Range );
	}

	internal static void NotifyWitnesses( GameObject body, Vector3 center, float range )
	{
		foreach ( var obj in body.Scene.FindInPhysics( new Sphere( center, range ) ) )
			obj.GetComponentInParent<MountedPawn>()?.NoticeBody( body, center );
	}
}

public sealed partial class MountedPawn
{
	[Property] public float BodyNoticeRadius { get; set; }
	[Property] public float BodyNoticeInterval { get; set; }
	[Property] public VoiceLine[] Carnage { get; set; }
	[Property, Alias( "BodyApproachDistance" )] public float WitnessSafeDistance { get; set; }
	GameObject lastBody, searchBody;

	internal void ReactToBodyContact( DeadBodyMarker marker )
	{
		if ( Health <= 0 || observation is not null || searchBody.IsValid() || danger.IsValid() || opponent.IsValid() || marker.Kicker == GameObject
			|| ActiveSchedule is not (WanderSchedule or WatchNoiseSchedule or InspectBodySchedule) ) return;
		var body = marker.GameObject;
		if ( marker.Kicker is null && ActiveSchedule is WatchNoiseSchedule watch && watch.Victim == body ) return;
		var center = body.GetBounds().Center;
		var kicker = IsLiveTarget( marker.Kicker ) ? marker.Kicker : null;
		var interest = kicker ?? body;
		var point = kicker?.WorldPosition ?? center;
		bool visible = WorldRotation.Forward.Dot( (point - GameObject.GetBounds().Center).Normal ) > 0.1f && HasLineOfSight( interest );
		bool armed = HasViolentWeapon;
		bool kickBack = Police ? !armed : armed;
		if ( visible && (kickBack ? BodyKickDuration <= 0 : !Police && SafeDistance <= 0) ) return;

		marker.Kicker = null;
		EndCurrentSchedule();
		if ( !visible ) observation = BumpedLines is { Length: > 0 } ? ComplainAboutBump( interest ) : Watch( point, interest, victim: body );
		else if ( Police && armed )
		{
			if ( kicker is null ) searchBody = body;
			else
			{
				var arrest = GetSchedule<PrepareArrestSchedule>();
				arrest.Suspect = kicker;
				if ( arrest.CanApproach( this ) ) observation = arrest;
				else Confront( kicker );
			}
		}
		else if ( kickBack )
		{
			var kick = GetSchedule<KickBodySchedule>();
			kick.ReturnBody = body;
			kick.Kicker = kicker;
			observation = kick;
		}
		else
		{
			var distance = SafeDistance * (1 + Cowardice);
			observation = kicker.IsValid() ? EscapeFrom( kicker, distance ) : EscapeNoise( center, distance );
			Vocalize( Screams );
		}
	}

	internal void NoticeBody( GameObject body, Vector3 center )
	{
		if ( body == lastBody || Health <= 0 || WitnessSafeDistance <= 0 || (!Police && SafeDistance <= 0)
			|| ActiveSchedule is not WanderSchedule || observation is not null || danger.IsValid() || opponent.IsValid() ) return;
		float viewCone = body.GetComponent<ZombieHead>().IsValid() ? 0.3f : 0.1f;
		if ( Vector3.Dot( WorldRotation.Forward, (center - EyePosition).Normal ) < viewCone || !HasLineOfSight( body ) ) return;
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
			if ( !pawn.Police && pawn.HasViolentWeapon ) pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
			AddTask( new LookAtTask( Body ) );
			AddTask( new ObserveBodyTask( this, 4 * (1 - pawn.Reactivity.Clamp( 0, 1 )) ) );
		}

		void Approach()
		{
			var pawn = (MountedPawn)Npc;
			var center = Body.GetBounds().Center;
			bool armed = pawn.HasViolentWeapon;
			bool armedBystander = armed && !pawn.Police;
			float distance = pawn.WitnessSafeDistance;
			if ( armed ) distance = System.MathF.Max( 150 * Units.InchesPerUnit, distance * 0.5f );
			if ( armedBystander ) distance *= 0.5f;
			if ( pawn.WorldPosition.Distance( center ) > distance )
				AddTask( new ApproachMovingTargetTask( Body, distance ) { Speed = pawn.Police ? pawn.Movement.RunSpeed : pawn.Movement.WalkSpeed } );
			if ( pawn.Police )
			{
				AddTask( new ContinueSearchTask( Body ) );
				return;
			}
			if ( armedBystander )
			{
				AddTask( new LookAtTask( Body ) );
				AddTask( new ConsiderBodyKickTask( Body, pawn.Curiosity ) );
				return;
			}
			if ( !pawn.hasVomited && pawn.VomitDuration > 0 && Game.Random.Float() >= pawn.Stomach )
				AddTask( new VomitTask() );
			else
			{
				if ( pawn.Carnage is { Length: > 0 } lines )
					AddTask( new SurprisedLineTask( Body, Game.Random.FromArray( lines ) ) );
				AddTask( new WaitTask( Game.Random.Float() ) );
			}
			AddTask( new FleeBodyTask( Body ) );
		}

		sealed class ObserveBodyTask( InspectBodySchedule inspection, float duration ) : WaitTask( duration )
		{
			protected override TaskResult OnUpdate()
			{
				if ( base.OnUpdate() == TaskResult.Running || FindBodyFire( inspection.Body ) is { Active: true } )
					return TaskResult.Running;
				inspection.Approach();
				return TaskResult.Success;
			}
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
			pawn.EquipWeapon( pawn.FarFirearm );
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
