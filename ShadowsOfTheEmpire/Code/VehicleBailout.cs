using Sandbox;

namespace ShadowsOfTheEmpire;

// Host-only free flight. The craft still owns the hull, damage and teardown.
internal struct VehicleBailout
{
	Vector3 velocity;
	float roll;

	internal void Begin( Vector3 departure, BaseChair seat, float bank = 0 )
	{
		velocity = departure;
		roll = bank;
		seat.Enabled = false;
	}

	internal bool Advance( BoxCollider hull, float dt, bool aircraft )
	{
		var root = hull.GameObject;
		var start = root.WorldPosition;
		var rotation = root.WorldRotation;
		var before = velocity;
		if ( aircraft )
		{
			// Sandbox bailout. Turn the horizontal momentum using the Outrider
			// flight turn limit. PC 473605 adds ten degrees of roll per tick.
			velocity = Rotation.FromYaw( 80 * dt ) * velocity + root.Scene.PhysicsWorld.Gravity * dt;
			roll += 10 * 60 * dt;
			var flat = velocity.WithZ( 0 );
			if ( flat.Length > 0 )
				rotation = Rotation.LookAt( velocity.Normal, Vector3.Up ) * Rotation.FromRoll( roll );
			else
				rotation *= Rotation.FromRoll( 10 * 60 * dt );
		}
		else velocity += Vector3.Down * (9.6f * PcMeshes.SwoopScale * dt);

		var end = start + (before + velocity) * (.5f * dt);
		var center = rotation * hull.Center;
		var hit = root.Scene.Trace.Box( hull.Scale, start + center, end + center )
			.Rotated( rotation ).IgnoreGameObjectHierarchy( root ).WithoutTags( "ragdoll", "trigger" ).Run();
		root.WorldRotation = rotation;
		if ( !hit.StartedSolid ) root.WorldPosition = hit.Hit ? hit.EndPosition - center : end;
		return hit.StartedSolid || hit.Hit;
	}
}
