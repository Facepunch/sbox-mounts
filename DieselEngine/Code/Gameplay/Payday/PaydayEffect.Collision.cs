namespace Diesel;

public sealed partial class PaydayEffect
{
	public int CollisionCount { get; private set; }
	public int CollisionTracesThisFrame { get; private set; }
	static float sceneTraceTime = -1;
	static int sceneTraces;

	void WorldCollision( Particle p, XmlNode op, Vector3 previous )
	{
		if ( p.Position.DistanceSquared( previous ) < .000001f ) return;
		// Share a per-frame trace budget across effects; Time.Now is constant within a frame.
		if ( sceneTraceTime != Time.Now ) { sceneTraceTime = Time.Now; sceneTraces = 0; }
		if ( CollisionTracesThisFrame >= 64 || sceneTraces >= 256 )
		{
			p.Position = previous;
			return;
		}
		CollisionTracesThisFrame++;
		sceneTraces++;
		var trace = Scene.Trace.Ray( previous, p.Position ).Radius( Math.Clamp( N( op, "radius" ) * Coordinates.Scale, 0, 64 ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		if ( Source.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Source );
		var hit = trace.Run();
		if ( !hit.Hit || hit.StartedSolid ) return;
		p.Position = hit.EndPosition + hit.Normal * .01f;
		Bounce( p, op, hit.Normal );
	}

	void PlaneCollision( Particle p, XmlNode op, Vector3 previous )
	{
		var center = Coordinates.Position( V( op, "center" ) );
		var normal = Coordinates.Position( V( op, "normal", Vector3.Up ) ).Normal;
		if ( op.Attribute( "relative" ) == "effect" )
		{
			center = WorldTransform.PointToWorld( center );
			normal = WorldRotation * normal;
		}
		float distance = Vector3.Dot( p.Position - center, normal );
		if ( distance >= 0 || Vector3.Dot( previous - center, normal ) < -.01f ) return;
		p.Position -= normal * distance;
		Bounce( p, op, normal );
	}

	void Bounce( Particle p, XmlNode op, Vector3 normal )
	{
		float incoming = Vector3.Dot( p.Velocity, normal );
		p.Contact = true;
		if ( incoming >= 0 ) return;
		p.Velocity -= normal * incoming * (1 + Math.Clamp( N( op, "elasticity" ), 0, 1 ));
		CollisionCount++;
		if ( !p.HadContact && -incoming >= Math.Max( .5f, N( op, "event_threshold_velocity" ) * Coordinates.Scale ) )
			SpawnChildren( p, "collision", op );
		foreach ( var teleporter in p.Atom.Element( "simulatorstack" )?.Elements( "teleporter" ) ?? [] )
			if ( teleporter.Attribute( "trigger_teleport" ) == "collision"
				&& teleporter.Attribute( "positioner" ) is "box" or "circle" )
			{
				Respawn( p, teleporter );
				if ( teleporter.Attribute( "teleport_event" ) == "true" ) SpawnChildren( p, "teleport", teleporter );
				break;
			}
	}
}
