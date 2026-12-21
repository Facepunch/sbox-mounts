using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record FormationSettings( Vector3[] Offsets, float Radius, float LookAhead, float DropHeight, float Interval, float Reach, float WalkRange );
	[Property] public FormationSettings Formation { get; set; }
	Vector3? formationPosition;

	Vector3? FindFormationPosition()
	{
		var eye = protectedPlayer.EyeTransform;
		var forward = Rotation.FromYaw( eye.Rotation.Yaw() ).Forward;
		var ray = Scene.Trace.IgnoreDynamic().WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( protectedPlayer.GameObject );
		var center = ray.Ray( eye.Position, eye.Position + forward * Formation.LookAhead ).Run().EndPosition;
		foreach ( var offset in Formation.Offsets )
		{
			var start = center + offset;
			if ( ray.Ray( eye.Position, start ).Run().Hit ) continue;
			var floor = ray.Ray( start, start + Vector3.Down * Formation.DropHeight ).Run();
			if ( !floor.Hit || floor.StartedSolid || Scene.NavMesh.GetClosestPoint( floor.EndPosition, Formation.Radius ) is not { } point ) continue;
			var spot = point + Vector3.Up * (Formation.Radius + 1);
			if ( ray.Ray( spot, spot ).Radius( Formation.Radius ).Run().StartedSolid ) continue;
			bool occupied = false;
			foreach ( var npc in Scene.GetSystem<NpcSystem>().Npcs )
			{
				if ( npc == this || npc is not MountedPawn { formationPosition: { } reserved } ) continue;
				if ( reserved.DistanceSquared( point ) >= 4 * Formation.Radius * Formation.Radius ) continue;
				occupied = true;
				break;
			}
			if ( !occupied ) return point;
		}
		return null;
	}

	sealed class FormationSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart() => AddTask( new FollowFormation() );
		protected override void OnEnd()
		{
			((MountedPawn)Npc).formationPosition = null;
			Npc.Movement.Stop();
		}
	}

	sealed class FollowFormation : BaseTask
	{
		TimeUntil nextUpdate;
		protected override TaskResult OnUpdate()
		{
			var monkey = (MountedPawn)Npc;
			if ( !monkey.protectedPlayer.IsValid() || !monkey.protectedPlayer.Active ) return TaskResult.Success;
			if ( nextUpdate > 0 ) return TaskResult.Running;
			nextUpdate = monkey.Formation.Interval;
			monkey.formationPosition = monkey.FindFormationPosition();
			if ( monkey.formationPosition is not { } point || monkey.WorldPosition.Distance( point ) <= monkey.Formation.Reach )
			{
				if ( monkey.Movement.MoveTarget.HasValue ) monkey.Movement.Stop();
			}
			else
			{
				float speed = monkey.WorldPosition.Distance( point ) < monkey.Formation.WalkRange ? monkey.Movement.WalkSpeed : monkey.Movement.RunSpeed;
				monkey.Movement.MoveTo( point, monkey.Formation.Reach, speed );
			}
			return TaskResult.Running;
		}
	}
}
