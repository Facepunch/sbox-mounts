using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Numerics = System.Numerics;

namespace FromSoftware;

[StructLayout( LayoutKind.Sequential, Pack = 1 )]
struct ModelVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 Uv;
	[VertexLayout.TexCoord( 1 )] public Vector2 Uv2;
	[VertexLayout.TexCoord( 4 )] public Vector4 BakedUv;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.BlendIndices] public Color32 BlendIndices;
	[VertexLayout.BlendWeight] public Color32 BlendWeights;
}

static class ModelMeshes
{
	static readonly ConditionalWeakTable<Model, Material[]> kept = new();

	/// <summary>
	/// Keeps the materials of a model for as long as the model. It does not do so by itself: the engine lets go of materials
	/// nobody holds, and what is first drawn after that is covered in red and black squares.
	/// </summary>
	public static Model KeepMaterials( this Model model )
	{
		if ( model.IsValid() ) kept.AddOrUpdate( model, model.Materials.ToArray() );
		return model;
	}

	/// <summary>Adds a model's meshes from vertices that are converted already, without the optional parts that have no bit in <paramref name="parts"/>.</summary>
	public static void Add( ModelBuilder builder, Flver model, MaterialLibrary materials, ModelVertex[][] converted, ulong parts = ~0ul )
	{
		foreach ( var (number, source) in model.Meshes.Index() )
		{
			if ( source.Indices.Length == 0 || IsHidden( model.Materials[source.Material].Name, parts ) ) continue;
			var vertices = converted[number];
			var mesh = new Mesh( materials.Get( model, source.Material, source.TwoSided ) ) { Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) };
			mesh.CreateVertexBuffer<ModelVertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( source.Indices.Length, source.Indices );
			builder.AddMesh( mesh );
		}
	}

	/// <summary>Something without a size, as the engine reads the bones of a model that has nothing to draw differently.</summary>
	public static void AddNothing( ModelBuilder builder ) => builder.AddMesh( Nothing() );

	static Mesh Nothing()
	{
		var mesh = new Mesh( Material.Load( "materials/default.vmat" ) );
		mesh.CreateVertexBuffer<ModelVertex>( 3, new ModelVertex[3] );
		mesh.CreateIndexBuffer( 3, new int[] { 0, 1, 2 } );
		return mesh;
	}

	// Characters carry every weapon they might use, in materials named after the part: #01#, or #6# for some hair

	/// <summary>The number of the optional part a material belongs to, or -1.</summary>
	internal static int PartOf( string material ) =>
		material.StartsWith( '#' ) && material.IndexOf( '#', 1 ) is > 1 and < 4 and var end && int.TryParse( material.AsSpan( 1, end - 1 ), out var part ) && part is >= 0 and < 64 ? part : -1;

	internal static bool IsHidden( string material, ulong parts ) =>
		PartOf( material ) is >= 0 and var part && (parts & 1ul << part) == 0;

	public static ModelVertex Convert( in Flver.Vertex v, byte[] bones )
	{
		byte Bone( int index ) => bones is not null && index < bones.Length ? bones[index] : (byte)0;

		// Weights are stored as fractions, and have to add up to exactly 255
		var total = v.Weights.x + v.Weights.y + v.Weights.z + v.Weights.w;
		var weights = total > 0.001f ? v.Weights / total : new Vector4( 1, 0, 0, 0 );
		int y = (int)MathF.Round( weights.y * 255 ), z = (int)MathF.Round( weights.z * 255 ), w = (int)MathF.Round( weights.w * 255 );

		// Rounding can make them too much together, which would push the vertex away from the middle of the map
		if ( y + z + w > 255 )
		{
			if ( y >= z && y >= w ) y = 255 - z - w;
			else if ( z >= w ) z = 255 - y - w;
			else w = 255 - y - z;
		}

		// Trees have none, and any direction along the surface will do for them
		var tangent = Space.Direction( new Numerics.Vector3( v.Tangent.X, v.Tangent.Y, v.Tangent.Z ) ).Normal;
		if ( tangent.LengthSquared < 0.5f )
		{
			var normal = Space.Direction( v.Normal ).Normal;
			tangent = normal.Cross( MathF.Abs( normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward ).Normal;
		}

		return new ModelVertex
		{
			Position = Space.Position( v.Position ),
			Normal = Space.Direction( v.Normal ).Normal,
			Tangent = new Vector4( tangent, v.Tangent.W < 0 ? 1 : -1 ),
			Uv = v.Uv,
			Uv2 = v.Uv2,
			BakedUv = new Vector4( v.LastUv.x, v.LastUv.y, 0, 0 ),
			Color = v.Color,
			BlendIndices = new Color32( Bone( v.Bones.A ), Bone( v.Bones.B ), Bone( v.Bones.C ), Bone( v.Bones.D ) ),
			BlendWeights = new Color32( (byte)(255 - y - z - w), (byte)y, (byte)z, (byte)w )
		};
	}
}

/// <summary>A model without a skeleton: an object, a weapon, armor or a piece of a map. It breaks into another one if it has <paramref name="pieces"/>.</summary>
class ModelLoader( string file, string[] textureFolders, string pieces = null ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var data = Host.OpenArchive( file );
		if ( GameMount.ReadModel( data ) is not { } model ) return Model.Builder.WithName( Path ).Create();

		// Pieces of maps have their collision in files of their own
		return Build( Host, Path, model, textureFolders, Flver.IsFlver( data, 0, data.Length ) ? null : data, pieces: pieces );
	}

	/// <summary>
	/// Builds a model that does not move by itself, without the optional parts that have no bit in <paramref name="parts"/>. It collides
	/// as <paramref name="archive"/> says or with a simple hull, or not at all without an archive.
	/// </summary>
	internal static Model Build( GameMount host, string path, Flver model, string[] textureFolders, ArchiveData archive, ulong parts = ~0ul, string pieces = null )
	{
		var builder = Model.Builder.WithName( path );
		var meshes = model.Meshes.Select( x => x.Vertices.Select( y => ModelMeshes.Convert( y, null ) ).ToArray() ).ToArray();
		var points = new List<Vector3>();
		var indices = new List<int>();
		foreach ( var (number, mesh) in model.Meshes.Index() )
		{
			if ( ModelMeshes.IsHidden( model.Materials[mesh.Material].Name, parts ) ) continue;
			var first = points.Count;
			points.AddRange( meshes[number].Select( x => x.Position ) );
			indices.AddRange( mesh.Indices.Select( x => x + first ) );
		}

		var materials = new MaterialLibrary( host, path, textureFolders );
		ModelMeshes.Add( builder, model, materials, meshes, parts );
		if ( indices.Count == 0 ) return builder.Create();
		builder.AddTraceMesh( points, indices );
		if ( archive is null )
		{
			// Only pieces of maps have none
			var piece = builder.Create().KeepMaterials();
			WaterAreas.Remember( piece, model.Meshes.Index().Where( x => materials.IsWater( model.Materials[x.Item.Material] ) ).Select( x => (meshes[x.Index].Select( y => y.Position ).ToArray(), x.Item.Indices) ) );
			return piece;
		}

		var hulls = ReadCollision( archive ).SelectMany( x => x.Hulls.Concat<IReadOnlyCollection<Vector3>>( Shapes.Patches( x.Vertices, x.Indices ) ) ).ToArray();
		foreach ( var hull in hulls.Length > 0 ? hulls : [points] ) builder.AddCollisionHull( Shapes.Hull( hull ) );
		builder.WithMass( Shapes.Weight( hulls.Length > 0 ? hulls : [points] ) );
		if ( pieces is not null ) BrokenLoader.AddTo( builder, pieces );
		return builder.Create().KeepMaterials();
	}

	/// <summary>
	/// What is solid about an object. What is part of a building, like floors that can break, has triangles, and everything that moves
	/// or shatters has simple shapes.
	/// </summary>
	internal static List<HavokCollision.Body> ReadCollision( ArchiveData data )
	{
		var file = Bnd3.Read( data ).FirstOrDefault( x => x.Name.EndsWith( ".hkx", StringComparison.OrdinalIgnoreCase ) );
		if ( file.Name is null ) return [];

		try
		{
			return HavokCollision.Read( data.Slice( file.Offset, file.Size ).ToArray() );
		}
		catch ( Exception e )
		{
			Log.Warning( $"No collision for {file.Name}: {e.Message}" );
			return [];
		}
	}
}

/// <summary>
/// What is solid of an object that stands still in a map, with every triangle. Triangles do not collide with other triangles, such as those
/// of the ground, so the same object is made of solid pieces where it can move.
/// </summary>
class ObjectCollisionLoader( string file ) : ResourceLoader<GameMount>
{
	public const string Suffix = "_collision";

	/// <summary>Doors, gates and lifts are at least this tall. Nothing opens them here, so they would close off most of a map.</summary>
	const float DoorHeight = 72;

	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path );
		using var data = Host.OpenArchive( file );
		var moves = Bnd3.Read( data ).Any( x => x.Name.EndsWith( ".anibnd", StringComparison.OrdinalIgnoreCase ) && !x.Name.EndsWith( "_1.anibnd", StringComparison.OrdinalIgnoreCase ) );
		foreach ( var body in ModelLoader.ReadCollision( data ) )
		{
			if ( body.Indices.Count > 0 ) builder.AddCollisionMesh( body.Vertices, body.Indices );
			if ( moves && body.Hulls.Count > 0 && BBox.FromPoints( body.Hulls.SelectMany( x => x ) ).Size.z >= DoorHeight ) continue;
			foreach ( var hull in body.Hulls ) builder.AddCollisionHull( Shapes.Hull( hull ) );
		}

		return builder.Create();
	}
}
