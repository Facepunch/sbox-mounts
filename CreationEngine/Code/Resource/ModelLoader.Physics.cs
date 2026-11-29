using CreationEngine.Formats;

namespace CreationEngine;

public sealed partial class ModelLoader
{
	void AddCollision( ModelBuilder builder, NifCollision collision )
	{
		var units = Host.Units;

		// Triangle meshes can't be simulated, so nothing is lost by giving each of their surfaces its own body.
		// Everything else has to stay in one.
		bool isStatic = collision.Meshes.Count > 0;
		var bodies = new Dictionary<string, PhysicsBodyBuilder>();

		PhysicsBodyBuilder BodyFor( uint material )
		{
			var name = Host.SurfaceFor( material );
			var key = isStatic ? name : "";
			if ( !bodies.TryGetValue( key, out var body ) )
				bodies[key] = body = builder.AddBody( isStatic ? 0 : collision.Mass, Surface.FindByName( name ) );
			return body;
		}

		foreach ( var hull in collision.Hulls )
			BodyFor( hull.Material ).AddHull( hull.Points.Select( units.ToPosition ).ToArray() );

		foreach ( var sphere in collision.Spheres )
			BodyFor( sphere.Material ).AddSphere( new Sphere( units.ToPosition( sphere.Center ), sphere.Radius * units.Scale ) );

		foreach ( var capsule in collision.Capsules )
			BodyFor( capsule.Material ).AddCapsule( new Capsule( units.ToPosition( capsule.A ), units.ToPosition( capsule.B ), capsule.Radius * units.Scale ) );

		foreach ( var mesh in collision.Meshes.Where( x => x.Indices.Count > 0 ) )
			BodyFor( mesh.Material ).AddMesh( mesh.Vertices.Select( units.ToPosition ).ToArray(), mesh.Indices.Select( x => (uint)x ).ToArray(), default );
	}
}
