using System.Runtime.InteropServices;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds what's seen of a chunk of a worldspace from afar, around its south west corner.
/// </summary>
sealed class LodBuilder
{
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.Color] public Color32 Color;
		/// <summary>The cell it belongs to, as <see cref="CellBit"/> has it, and a corner of those that face the view.</summary>
		[VertexLayout.TexCoord( 4 )] public Vector4 Cell;
	}

	readonly record struct Part( Kind Kind, SurfaceMaterial Surface, Vertex[] Vertices, int[] Indices );

	enum Kind { Land, Water, Objects, Trees }

	readonly CreationMount host;
	readonly DistantLod lod;
	readonly LodChunk chunk;
	readonly List<Part> parts = [];
	// What was read ahead of time.
	readonly List<object> prepared = [];

	/// <summary>Whether a chunk of a level has parts for each of its cells.</summary>
	public static bool HasCells( LodChunk chunk ) => chunk.Level == 4;

	/// <summary>The place of a cell among those of a chunk that has parts for each of them.</summary>
	public static int CellBit( LodChunk chunk, CellIndex cell ) => (cell.X - chunk.X) * chunk.Level + cell.Y - chunk.Y;

	/// <summary>
	/// Can be done on any thread.
	/// </summary>
	/// <param name="host">The game.</param>
	/// <param name="lod">What the chunk is part of.</param>
	/// <param name="chunk">The chunk.</param>
	/// <param name="treeTypes">The kinds of trees, for only those. Null for everything else.</param>
	public LodBuilder( CreationMount host, DistantLod lod, LodChunk chunk, IReadOnlyDictionary<int, LodTreeType> treeTypes )
	{
		(this.host, this.lod, this.chunk) = (host, lod, chunk);
		if ( treeTypes is not null )
		{
			if ( host.HasFile( lod.TreesPath( chunk ) ) )
				AddTrees( DistantLod.ReadTrees( host.ReadFile( lod.TreesPath( chunk ) ) ), treeTypes );
			return;
		}

		Read( lod.LandPath( chunk ), AddLand );
		Read( lod.ObjectsPath( chunk ), AddObjects );
		foreach ( var texture in parts.Where( x => x.Surface is not null ).SelectMany( x => x.Surface.Textures ) )
			host.PrepareTexture( texture, prepared );
	}

	void Read( string path, Action<NifFile, NifShape> add )
	{
		if ( !host.HasFile( path ) )
			return;

		var file = host.OpenNif( path );
		foreach ( var shape in new NifScene( file ).Shapes )
			add( file, shape );
	}

	void AddLand( NifFile file, NifShape shape )
	{
		var surface = file.Format.ReadMaterial( file, shape );
		// Only water has no material.
		var vertices = BuildVertices( shape, default );
		parts.Add( new Part( surface is null ? Kind.Water : Kind.Land, surface, vertices, shape.Indices ) );
	}

	void AddObjects( NifFile file, NifShape shape )
	{
		if ( file.Format.ReadMaterial( file, shape ) is not { } surface )
			return;

		var vertices = BuildVertices( shape, new CellIndex( chunk.X, chunk.Y ).Origin );
		if ( HasCells( chunk ) && shape.Segments is { } segments )
		{
			for ( int i = 0; i < shape.Indices.Length; i++ )
				vertices[shape.Indices[i]].Cell.x = segments[i / 3];
		}
		parts.Add( new Part( Kind.Objects, surface, vertices, shape.Indices ) );
	}

	Vertex[] BuildVertices( NifShape shape, Vector3 origin )
	{
		var transform = shape.Transform with { Translation = shape.Transform.Translation - origin };
		var vertices = new Vertex[shape.Positions.Length];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var normal = shape.Normals is { } normals ? Units.ToDirection( transform.Rotate( normals[i] ) ).Normal : Vector3.Up;
			var tangent = shape.TangentsU is { } us ? Units.ToDirection( transform.Rotate( us[i] ) ) : Vector3.Right;
			var along = shape.TangentsV is { } vs ? Units.ToDirection( transform.Rotate( vs[i] ) ) : Vector3.Forward;
			tangent = (tangent - normal * Vector3.Dot( normal, tangent )).Normal;
			vertices[i] = new Vertex
			{
				Position = host.Units.ToPosition( transform.Apply( shape.Positions[i] ) ),
				Normal = normal,
				Tangent = new Vector4( tangent, Vector3.Dot( Vector3.Cross( normal, tangent ), along ) < 0 ? -1 : 1 ),
				TexCoord = shape.TexCoords?[i] ?? default,
				Color = shape.Colors?[i] ?? Color32.White,
			};
		}
		return vertices;
	}

	/// <summary>
	/// Trees are pictures that face the view, which the shader turns.
	/// </summary>
	void AddTrees( List<LodTree> trees, IReadOnlyDictionary<int, LodTreeType> types )
	{
		var origin = new CellIndex( chunk.X, chunk.Y ).Origin;
		var vertices = new List<Vertex>( trees.Count * 4 );
		var indices = new List<int>( trees.Count * 6 );
		foreach ( var tree in trees )
		{
			if ( !types.TryGetValue( tree.Type, out var type ) )
				continue;

			int first = vertices.Count;
			int cell = CellBit( chunk, CellIndex.At( tree.Position ) );
			float half = type.Width * tree.Scale * host.Units.Scale / 2;
			for ( int corner = 0; corner < 4; corner++ )
			{
				bool right = (corner & 1) != 0, top = (corner & 2) != 0;
				vertices.Add( new Vertex
				{
					Position = host.Units.ToPosition( tree.Position - origin + new Vector3( 0, 0, top ? type.Height * tree.Scale : 0 ) ),
					Normal = Vector3.Up,
					Tangent = new Vector4( Vector3.Forward, 1 ),
					TexCoord = new Vector2( right ? type.UvMax.x : type.UvMin.x, top ? type.UvMin.y : type.UvMax.y ),
					Color = Color32.White,
					Cell = new Vector4( cell, right ? half : -half, 0, 0 ),
				} );
			}
			indices.AddRange( [first, first + 1, first + 3, first, first + 3, first + 2] );
		}
		if ( indices.Count > 0 )
			parts.Add( new Part( Kind.Trees, null, vertices.ToArray(), indices.ToArray() ) );
	}

	/// <summary>The model of what there is besides water, and that of the water. They're null if there's none.</summary>
	/// <param name="treeMaterial">The material of trees.</param>
	public (Model Solid, Model Water) Build( Material treeMaterial ) =>
		(Build( parts.Where( x => x.Kind != Kind.Water ), treeMaterial ), Build( parts.Where( x => x.Kind == Kind.Water ), treeMaterial ));

	Model Build( IEnumerable<Part> included, Material treeMaterial )
	{
		var name = $"{host.Ident}/lod/{lod.Name}.{chunk.Suffix}";
		var builder = Model.Builder.WithName( name );
		var materials = new List<Material>();
		int count = 0;
		foreach ( var part in included )
		{
			var partName = $"{name}_{count++}";
			var material = part.Kind switch
			{
				// Each chunk has textures of its own, so there's nothing to share, and it goes away along with the chunk.
				Kind.Land => WorldMaterials.DescribeDistantLand( host, part.Surface ).Create( partName ),
				Kind.Objects => host.MaterialFor( WorldMaterials.DescribeDistantObjects( host, part.Surface ) ),
				Kind.Trees => treeMaterial,
				_ => host.MaterialFor( WorldMaterials.DescribeWater() )
			};

			materials.Add( material );
			float margin = part.Kind == Kind.Trees ? part.Vertices.Max( x => x.Cell.y ) : 0;
			var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( part.Vertices.Select( x => x.Position ) ).Grow( margin ) };
			mesh.CreateVertexBuffer<Vertex>( part.Vertices.Length, part.Vertices );
			mesh.CreateIndexBuffer( part.Indices.Length, part.Indices );
			builder.AddMesh( mesh );
		}
		if ( count == 0 )
			return null;

		var model = builder.Create();
		Dependencies.Keep( model, materials );
		return model;
	}
}
