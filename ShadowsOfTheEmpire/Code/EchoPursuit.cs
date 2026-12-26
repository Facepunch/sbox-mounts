using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Echo ground actors and the flying menu probe share acquisition, turning,
// obstruction checks and the decision to close or engage.
internal static class EchoPursuit
{
	internal static Component Select( Component actor, Vector3 eye, Vector3 facing, float sightSquared, bool scanning,
		Component blocked = null, bool allowHidden = true ) =>
		ImperialTargets.Nearest( actor, eye, facing, scanning ? -.2f : -1,
			scanning ? sightSquared * 288 : float.PositiveInfinity, true, !scanning && allowHidden, blocked );

	internal static bool Clear( Component actor, Vector3 eye, Component target, Vector3 point )
	{
		var hit = actor.Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( actor.GameObject ).Run();
		return !hit.Hit || ImperialTargets.BelongsTo( hit.GameObject, target );
	}

	internal static float Turn( Component actor, Vector3 facing, Vector3 flat, bool limited, float dt )
	{
		if ( flat.LengthSquared == 0 ) return 0;
		float turn = (flat.EulerAngles.yaw - facing.EulerAngles.yaw + 540) % 360 - 180;
		if ( limited ) turn = Math.Clamp( turn, -40, 40 );
		actor.WorldRotation = Rotation.FromYaw( turn * 4 * dt ) * actor.WorldRotation;
		return facing.Dot( flat.Normal );
	}

	internal static bool Advance( Component actor, BBox bounds, Vector3 step )
	{
		var end = actor.WorldPosition + step;
		var trace = actor.Scene.Trace.Box( bounds, actor.WorldPosition, end ).IgnoreGameObjectHierarchy( actor.GameObject ).Run();
		if ( trace.Hit || trace.StartedSolid ) return false;
		actor.WorldPosition = end;
		return true;
	}

	internal static bool CanEngage( bool aiming, float distanceSquared, float farSquared ) =>
		aiming || distanceSquared < farSquared;
}
