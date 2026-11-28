using CreationEngine.Formats;
using static CreationEngine.Units;

namespace CreationEngine;

public sealed partial class ModelLoader
{
	static void AddCollision( ModelBuilder builder, NifCollision collision )
	{
		// Triangle meshes can't be simulated, so nothing is lost by giving each of their surfaces its own body.
		// Everything else has to stay in one.
		bool isStatic = collision.Meshes.Count > 0;
		var bodies = new Dictionary<string, PhysicsBodyBuilder>();

		PhysicsBodyBuilder BodyFor( uint material )
		{
			var name = SurfaceFor( material );
			var key = isStatic ? name : "";
			if ( !bodies.TryGetValue( key, out var body ) )
				bodies[key] = body = builder.AddBody( isStatic ? 0 : collision.Mass, Surface.FindByName( name ) );
			return body;
		}

		foreach ( var hull in collision.Hulls )
			BodyFor( hull.Material ).AddHull( hull.Points.Select( ToPosition ).ToArray() );

		foreach ( var sphere in collision.Spheres )
			BodyFor( sphere.Material ).AddSphere( new Sphere( ToPosition( sphere.Center ), sphere.Radius * Scale ) );

		foreach ( var capsule in collision.Capsules )
			BodyFor( capsule.Material ).AddCapsule( new Capsule( ToPosition( capsule.A ), ToPosition( capsule.B ), capsule.Radius * Scale ) );

		foreach ( var mesh in collision.Meshes.Where( x => x.Indices.Count > 0 ) )
			BodyFor( mesh.Material ).AddMesh( mesh.Vertices.Select( ToPosition ).ToArray(), mesh.Indices.Select( x => (uint)x ).ToArray(), default );
	}

	/// <summary>
	/// The surface for a Havok material, which are hashes of names that don't come with the mesh.
	/// </summary>
	static string SurfaceFor( uint material ) => material switch
	{
		500811281 or 3070783559 or 365420259 or 1461712277 or 1803571212 or 732141076 or 790784366 => "wood",
		1288358971 or 2229413539 or 1305674443 or 1060167844 or 3969592277 or 2022742644 or 3708432437 or 3702389584
			or 3589100606 or 2742858142 or 3387452107 or 2617944780 or 3725505938 => "metal",
		3106094762 or 428587608 or 1486385281 or 2168343821 or 398949039 or 1560365355 => "dirt",
		1848600814 => "grass",
		3839073443 or 1286705471 or 3424720541 or 617099282 => "fabric",
		591247106 or 2974920155 => "flesh",
		3739830338 or 493553910 or 2025794648 or 873356572 => "glass",
		781661019 => "ceramic",
		1024582599 => "water",
		_ => "default" // stone, which is most of Skyrim
	};
}
