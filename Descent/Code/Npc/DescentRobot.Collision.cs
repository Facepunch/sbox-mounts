using System;

namespace Descent;

// SceneTrace.WithoutTags reads a params array. Keep the constant filters
// private and shared, while the trace and its ignored objects stay local.
internal static class DescentTraceFilters
{
	static readonly string[] Triggers = ["trigger"];
	internal static SceneTrace WithoutTriggers( this SceneTrace trace ) => trace.WithoutTags( Triggers );
}

// Port of descent_collision.lua (movement trace filter, collision bounds, collision angles)
// plus the VJ/Source facilities it relied on: an axis-aligned hull trace and a velocity mover.
public sealed partial class DescentRobot
{
	static readonly string[] MovementExclusions = ["descent_robot", "trigger"];
	static readonly string[] FloorExclusions = ["player", "npc", "descent_robot", "descent_shot", "trigger"];

	Vector3 _collisionCenter, _collisionExtent;
	BBox _bounds;
	Vector3 _velocity;

	/// <summary>ent:GetVelocity() / SetLocalVelocity().</summary>
	internal Vector3 Velocity { get => _velocity; set => _velocity = value; }

	/// <summary>The current axis-aligned collision hull, relative to the origin (OBBMins/OBBMaxs).</summary>
	internal BBox Hull => _bounds;

	/// <summary>Descent_GetCollisionBounds(angles): the AABB of the model's bounds rotated to <paramref name="angles"/>.</summary>
	internal BBox GetCollisionBounds( Rotation angles )
	{
		var b = PolyModelLoader.Bounds( PolyModel );
		float scale = GameObject.WorldScale.x;
		_collisionCenter = b.Center * scale;
		_collisionExtent = b.Size * (0.5f * scale);
		var center = angles * _collisionCenter;
		var e = _collisionExtent;
		Vector3 forward = angles.Forward, right = angles.Right, up = angles.Up;
		var extent = new Vector3(
			MathF.Abs( forward.x ) * e.x + MathF.Abs( right.x ) * e.y + MathF.Abs( up.x ) * e.z,
			MathF.Abs( forward.y ) * e.x + MathF.Abs( right.y ) * e.y + MathF.Abs( up.y ) * e.z,
			MathF.Abs( forward.z ) * e.x + MathF.Abs( right.z ) * e.y + MathF.Abs( up.z ) * e.z );
		return new BBox( center - extent, center + extent );
	}

	void CollisionBoundsFromModel() => _bounds = GetCollisionBounds( WorldRotation );

	/// <summary>
	/// Descent_MovementTraceFilter: robots never collide with each other (descent_robot_collisions.lua
	/// ShouldCollide hook), so every hull trace excludes this object and the "descent_robot" tag.
	/// </summary>
	internal SceneTrace HullTrace( Vector3 from, Vector3 to, BBox hull, GameObject alsoIgnore = null )
	{
		var trace = Scene.Trace.Box( hull, from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( MovementExclusions );
		if ( alsoIgnore.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Body( alsoIgnore ) );
		return trace;
	}

	internal SceneTraceResult MovementHull( Vector3 from, Vector3 to, GameObject alsoIgnore = null )
		=> HullTrace( from, to, _bounds, alsoIgnore ).Run();

	/// <summary>Descent_SetCollisionAngles: rotate only if the new hull isn't stuck in something.</summary>
	internal bool SetCollisionAngles( Rotation angles )
	{
		var hull = GetCollisionBounds( angles );
		var pos = WorldPosition;
		var trace = HullTrace( pos, pos, hull ).Run();
		if ( trace.StartedSolid ) return false;
		WorldRotation = angles;
		_bounds = hull;
		return true;
	}
}
