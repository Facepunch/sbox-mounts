using System.Numerics;
using Sandbox.ModelEditor.Nodes;

namespace Unity;

/// <param name="place">Where the model's own origin is, if it isn't the object's.</param>
/// <param name="pieces">The models that it breaks into.</param>
internal sealed class ModelLoader( ModelSource source, Matrix4x4? place = null, string[] pieces = null ) : ResourceLoader<GameMount>
{
	/// <summary>How fast a breakable prop has to hit something, which is about what it reaches by falling off a table.</summary>
	const float BreakSpeed = 200;
	const float PieceTime = 10;

	protected override object Load()
	{
		var root = source.Root;
		var builder = Model.Builder.WithName( Path );
		var meshes = new Dictionary<ObjectRef, MeshData>();
		MeshData Mesh( ObjectRef asset )
		{
			if ( asset.IsNull ) return null;
			return meshes.TryGetValue( asset, out var mesh ) ? mesh : meshes[asset] = new( Host.Data, asset );
		}

		var size = place ?? Matrix4x4.CreateScale( source.Scale.x, source.Scale.y, source.Scale.z );
		foreach ( var group in source.Parts.SelectMany( Surfaces ).GroupBy( s => s.Material ) )
		{
			var vertices = new List<Vertex>();
			var indices = new List<int>();
			foreach ( var (_, part, surface) in group )
			{
				var mesh = Mesh( part.Mesh );
				var matrix = part.Node.RelativeTo( root ) * size;
				int first = vertices.Count;
				vertices.AddRange( Geometry.Vertices( mesh, mesh.SubMeshes[surface], matrix ) );
				indices.AddRange( Geometry.Indices( mesh, mesh.SubMeshes[surface], matrix ).Select( i => i + first ) );
			}
			if ( indices.Count == 0 ) continue;

			var result = new Mesh( Host.LoadMaterial( group.Key ) ) { Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) ) };
			result.CreateVertexBuffer( vertices.Count, vertices );
			result.CreateIndexBuffer( indices.Count, indices );
			builder.AddMesh( result );
		}

		if ( source.Shapes.Count > 0 )
		{
			var material = source.Shapes.Select( s => s.Shape.Surface ).FirstOrDefault( s => s is not null );
			var body = builder.AddBody( source.Body?.Mass ?? 0, Surface.FindByName( Host.SurfaceName( material ) ) );
			foreach ( var (node, shape) in source.Shapes )
				Geometry.AddShape( body, Mesh( shape.Mesh ), shape, node.RelativeTo( root ) * size, source.Body is not null );
		}
		if ( pieces is { Length: > 0 } )
		{
			builder.WithData( new ModelPropData { Health = 1, MinImpactDamageSpeed = BreakSpeed, ImpactDamage = Math.Max( (source.Body?.Mass ?? 0) / 10, 1 ) } );
			builder.WithData( Array.ConvertAll( pieces, p => new ModelBreakPiece { Model = p, FadeTime = PieceTime, CollisionTags = "debris", IsClientOnly = true } ) );
		}
		return builder.Create();

		IEnumerable<(ObjectRef Material, ModelSource.Part Part, int Surface)> Surfaces( ModelSource.Part part )
		{
			int count = Math.Min( part.Renderer.Materials.Length, Mesh( part.Mesh ).SubMeshes.Length );
			for ( int i = 0; i < count; i++ ) yield return (part.Renderer.Materials[i], part, i);
		}
	}
}
