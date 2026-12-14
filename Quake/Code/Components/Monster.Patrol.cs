using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Tasks;
using Sandbox.Npcs;

namespace Quake;

public abstract partial class Monster
{
	[Property] public Vector3[] Patrol { get; set; }
	[Property] public int LoopTo { get; set; } = -1;
	[Property] public Mods.Copper.PathCorner PatrolCorner { get; set; }
	[Property] public string CornerSound { get; set; }
	private int patrolIndex;
	private TimeUntil patrolWait;
	private Vector3? lastCorner;

	private BaseSchedule SelectPatrol( CombatIdleSchedule idle )
	{
		if ( patrolWait > 0 ) return GetSchedule<WaitAtCorner>();
		if ( PatrolCorner.IsValid() ) return GetSchedule<FollowRoute>();
		if ( lastCorner is { } post ) idle.Post = post;
		else if ( Patrol is { Length: > 0 } )
		{
			if ( patrolIndex >= 0 ) return GetSchedule<FollowRoute>();
			idle.Post = Patrol[^1];
		}
		return idle;
	}

	private sealed class WaitAtCorner : BaseSchedule
	{
		protected override void OnStart() => AddTask( new WaitTask( ((Monster)Npc).patrolWait ) );
	}

	private void ReachCorner()
	{
		if ( PatrolCorner.IsValid() )
		{
			var reached = PatrolCorner;
			lastCorner = WorldPosition;
			PatrolCorner = reached.PatrolTargets?.FirstOrDefault( corner => corner.IsValid() && !corner.Locked );
			patrolWait = PatrolCorner.IsValid() ? reached.Wait : 0;
			if ( PatrolCorner.IsValid() && CornerSound is not null ) MapAudio.Play( CornerSound, WorldPosition, attenuation: 2 );
			if ( reached.Yaw != 0 && (reached.Wait != 0 || !PatrolCorner.IsValid()) )
				WorldRotation = Rotation.FromYaw( reached.Yaw );
		}
		else if ( Patrol is { Length: > 0 } )
			patrolIndex = patrolIndex + 1 < Patrol.Length ? patrolIndex + 1 : LoopTo;
	}

	private sealed class FollowRoute : BaseSchedule
	{
		protected override void OnStart()
		{
			var monster = (Monster)Npc;
			if ( monster.Movement is NavigationLayer nav )
			{
				previousMode = nav.MovementMode;
				nav.MovementMode = NavigationLayer.MovementModes.Kinematic;
			}
			var corner = monster.PatrolCorner.IsValid() ? monster.PatrolCorner.WorldPosition : monster.Patrol[monster.patrolIndex];
			var destination = corner;
			if ( monster.Movement is FlyingLayer flyer )
				destination.z -= flyer.HoverHeight + (monster.Renderer.IsValid() ? monster.Renderer.LocalPosition.z : 0);
			AddTask( new WalkToCorner( monster, corner, destination ) { Speed = monster.Movement.WalkSpeed } );
		}

		private NavigationLayer.MovementModes previousMode;

		protected override void OnEnd()
		{
			((Monster)Npc).Patrolling = false;
			if ( Npc.Movement is NavigationLayer nav ) nav.MovementMode = previousMode;
		}
	}

	private sealed class WalkToCorner( Monster monster, Vector3 point, Vector3 destination ) : MoveToTask( destination, 16 )
	{
		private readonly NavMeshAgent agent = monster.GetComponent<NavMeshAgent>();
		private readonly BoxCollider hull = monster.GetComponent<BoxCollider>();
		private readonly BBox corner = BBox.FromPositionAndSize( point, 16 );

		protected override TaskResult OnUpdate()
		{
			var velocity = agent.IsValid() ? agent.Velocity.WithZ( 0 ) : Vector3.Zero;
			monster.Patrolling = monster.Movement.IsMoving || velocity.LengthSquared > 1;
			if ( !monster.Movement.IsMoving && velocity.LengthSquared > 1 )
				monster.WorldRotation = Rotation.Slerp( monster.WorldRotation, Rotation.LookAt( velocity.Normal ), monster.Movement.TurnSpeed * Time.Delta );
			// A path_corner fires when the monster hull touches its 16-unit trigger.
			var result = hull.IsValid() && hull.GetWorldBounds().Overlaps( corner ) ? TaskResult.Success : base.OnUpdate();
			if ( result == TaskResult.Success ) monster.ReachCorner();
			return result;
		}
	}
}
