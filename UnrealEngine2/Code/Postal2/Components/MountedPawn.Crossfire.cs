using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float Compassion { get; set; }
	[Property] public float Cowardice { get; set; }
	[Property] public VoiceLine[] ClearShotLines { get; set; }

	ClearShotSchedule pendingSideStep;

	bool TrySideStep()
	{
		if ( Stationary || pendingSideStep is not null ) return false;
		var facing = WorldRotation.Forward.WithZ( 0 );
		facing.x += Game.Random.Float( -0.0625f, 0.0625f );
		facing.y += Game.Random.Float( -0.0625f, 0.0625f );
		var side = facing.Normal.Cross( Vector3.Up ) * (Game.Random.Float() < 0.5f ? 1 : -1);
		for ( int i = 0; i < 2; ++i, side = -side )
		{
			var goal = WorldPosition + side * (Game.Random.Int( 100, 299 ) * Units.InchesPerUnit);
			if ( FindStepDestination( goal ) is not { } point || point.DistanceSquared( WorldPosition ) <= ClearShotSchedule.ArrivalRange * ClearShotSchedule.ArrivalRange ) continue;
			pendingSideStep = MoveForShot( point, false );
			EndCurrentSchedule();
			return true;
		}
		return false;
	}

	BaseSchedule CheckLineOfFire()
	{
		var end = opponent.GetComponent<MountedPawn>()?.CollisionCenter ?? CalculateAimPoint( opponent );
		var ray = Scene.Trace.Ray( CollisionCenter, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		var blocker = ray.Run().GameObject?.GetComponentInParent<MountedPawn>();
		if ( !blocker.IsValid() || blocker.GameObject == opponent || blocker.Health <= 0
			|| (!blocker.Authority && !SameGang( blocker ) && Game.Random.Float() >= Compassion) ) return null;
		if ( ray.IgnoreGameObjectHierarchy( opponent ).WithoutTags( "npc", "player" ).Run().Hit ) return null;
		if ( blocker.ActiveSchedule is GetDownSchedule { Response: OrderResponse.Pending or OrderResponse.Duck or OrderResponse.Flee } order && order.Shooter == GameObject || WarnFrightenedBystander( blocker ) ) return null;
		if ( SameGang( blocker ) ? blocker.ClearAllyShot( this ) : blocker.HearGetDown( this ) ) return null;

		var radius = GetComponent<NavMeshAgent>( true ).Radius;
		var distance = blocker.GetComponent<NavMeshAgent>( true ).Radius + radius + Game.Random.Float( 0, 4 * radius );
		var side = Vector3.Cross( (end - CollisionCenter).Normal, Vector3.Up );
		if ( Game.Random.Float() < 0.5f ) side = -side;
		if ( FindStepDestination( blocker.WorldPosition + side * distance, blocker.GameObject ) is not { } point
			|| point.DistanceSquared( WorldPosition ) <= ClearShotSchedule.ArrivalRange * ClearShotSchedule.ArrivalRange ) return null;

		return MoveForShot( point, !SameGang( blocker ) || Game.Random.Float() < 0.3f );
	}

	ClearShotSchedule MoveForShot( Vector3 point, bool callOut )
	{
		var move = GetSchedule<ClearShotSchedule>();
		move.Destination = point;
		move.Target = opponent;
		move.CallOut = callOut;
		return move;
	}

	bool WarnFrightenedBystander( MountedPawn blocker )
	{
		if ( blocker.Cowardice <= 0 || blocker.ActiveSchedule is not WanderSchedule || blocker.HasViolentWeapon
			|| blocker.observation is not null || Game.Random.Float() >= blocker.Cowardice * 0.5f ) return false;

		if ( Game.Random.Float() < blocker.Confidence )
		{
			blocker.FleeFromThreat( GameObject );
			return true;
		}
		var quake = blocker.GetSchedule<CrossfireSchedule>();
		quake.Shooter = this;
		quake.Target = opponent;
		blocker.observation = quake;
		blocker.EndCurrentSchedule();
		return true;
	}

	sealed class ClearShotSchedule : BaseSchedule
	{
		internal const float ArrivalRange = 70 * Units.InchesPerUnit;
		public Vector3 Destination;
		public GameObject Target;
		public bool CallOut;
		public override int Priority => SchedulePriorities.Combat;
		protected override bool ShouldCancel() => !IsLiveTarget( Target ) || ((MountedPawn)Npc).opponent != Target;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( CallOut && pawn.ClearShotLines is { Length: > 0 } lines )
				pawn.PlayVoice( Game.Random.FromArray( lines ).Path, false );
			AddTask( new MoveToTask( Destination, ArrivalRange ) { Speed = Npc.Movement.RunSpeed } );
		}
	}

	sealed class CrossfireSchedule : BaseSchedule
	{
		public MountedPawn Shooter;
		public GameObject Target;
		public override int Priority => SchedulePriorities.Survival;
		protected override bool ShouldCancel() => !Shooter.IsValid() || Shooter.Health <= 0 || Shooter.opponent != Target || !IsLiveTarget( Target );
		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			Npc.Movement.Stop();
			AddTask( new WatchBothTask( this ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class WatchBothTask( CrossfireSchedule crossfire ) : BaseTask
		{
			bool watchingShooter;
			float confidence;
			TimeUntil changeFocus;

			protected override void OnStart()
			{
				confidence = ((MountedPawn)Npc).Confidence;
				LookAt( crossfire.Shooter.GameObject );
				watchingShooter = true;
			}

			void LookAt( GameObject actor )
			{
				Npc.Animation.SetLookTarget( actor );
				changeFocus = 1 - ((MountedPawn)Npc).Reactivity;
			}

			protected override TaskResult OnUpdate()
			{
				if ( changeFocus > 0 ) return TaskResult.Running;
				if ( !watchingShooter )
				{
					confidence *= 2;
					if ( Game.Random.Float() <= confidence )
					{
						((MountedPawn)Npc).danger = crossfire.Shooter.GameObject;
						return TaskResult.Success;
					}
				}
				watchingShooter = !watchingShooter;
				LookAt( watchingShooter ? crossfire.Shooter.GameObject : crossfire.Target );
				return TaskResult.Running;
			}
		}
	}
}
