using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Sandbox wall adaptation. Inputs are PC units/second and already-scaled HP.
// A sweep starting inside a hull has no usable entry plane.
internal static class VehicleWall
{
	internal static bool Bounce( in SceneTraceResult hit, Vector3 velocity, float maxSpeed, float maxHealth,
		out Vector3 outgoing, out float damage, bool planar = false )
	{
		outgoing = velocity;
		damage = 0;
		if ( !hit.Hit || hit.StartedSolid || Math.Abs( hit.Normal.z ) >= .5f ) return false;
		var wall = hit.GameObject;
		if ( wall.IsValid() )
		{
			if ( wall.Tags.Has( "npc" ) || wall.Tags.Has( "player" ) || wall.Tags.Has( "vehicle" ) ||
				wall.GetComponentInParent<Component.IDamageable>() != null ||
				wall.GetComponentInParent<WalkerTowTarget>().IsValid() ) return false;
			if ( !wall.Tags.Has( "world" ) && hit.Body?.BodyType != PhysicsBodyType.Static &&
				wall.GetComponentInParent<Rigidbody>().IsValid() ) return false;
		}
		else if ( hit.Body?.BodyType != PhysicsBodyType.Static ) return false;

		var normal = (planar ? hit.Normal.WithZ( 0 ) : hit.Normal).Normal;
		float closing = -velocity.Dot( normal );
		if ( closing <= 0 ) return false;
		outgoing = velocity + normal * (2 * closing);
		// Match the Outrider's full-speed snap. Exponential throttle can
		// otherwise settle a few float increments short of lethal speed.
		float severity = closing >= maxSpeed - .05f ? 1 : closing / maxSpeed;
		damage = maxHealth * severity * severity;
		return true;
	}

	// The engine sweeps a rotated box about its center. After redirecting
	// the vehicle keep that center and clear any extra reach into the wall.
	internal static Vector3 Separate( in SceneTraceResult hit, BoxCollider hull,
		Rotation incoming, Rotation outgoing, float pad )
	{
		var n = hit.Normal;
		var size = hull.Scale;
		float Radius( Rotation r ) => (Math.Abs( n.Dot( r.Forward ) ) * size.x +
			Math.Abs( n.Dot( r.Left ) ) * size.y + Math.Abs( n.Dot( r.Up ) ) * size.z) * .5f;
		float clearance = pad + Math.Max( 0, Radius( outgoing ) - Radius( incoming ) );
		return hit.EndPosition - outgoing * hull.Center + n * clearance;
	}
}
