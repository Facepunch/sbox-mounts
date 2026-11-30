using System.Runtime.InteropServices;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds the land of an exterior cell, around its south west corner.
/// </summary>
sealed class LandBuilder
{
	/// <summary>How many times land's textures repeat along each side of a cell, going by what meshes that have the same ones do.</summary>
	const int Tiles = 24;

	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.TexCoord( 4 )] public Vector4 WeightsA;
		[VertexLayout.TexCoord( 5 )] public Vector4 WeightsB;
	}

	sealed record Quadrant( Vertex[] Vertices, int[] Indices, IReadOnlyList<LandTexture> Layers );

	readonly CreationMount host;
	readonly List<Quadrant> quadrants = [];

	public Landscape Land { get; }

	/// <summary>
	/// Can be done on any thread.
	/// </summary>
	/// <param name="host">The game.</param>
	/// <param name="land">The land.</param>
	/// <param name="hidden">A bit for each quadrant to leave out.</param>
	public LandBuilder( CreationMount host, Landscape land, int hidden )
	{
		this.host = host;
		Land = land;
		for ( int i = 0; i < Landscape.Quadrants; i++ )
		{
			if ( (hidden >> i & 1) == 0 )
				quadrants.Add( BuildQuadrant( i ) );
		}
	}

	/// <summary>Read the textures ahead of time.</summary>
	/// <param name="kept">What has to be kept for that to be of any use.</param>
	public void PrepareTextures( ICollection<object> kept )
	{
		foreach ( var layer in quadrants.SelectMany( x => x.Layers ).Distinct() )
		{
			host.PrepareTexture( layer.Color, kept );
			host.PrepareTexture( layer.Normal, kept );
		}
	}

	Quadrant BuildQuadrant( int quadrant )
	{
		const int size = Landscape.QuadrantSize;
		var layers = Land.Layers[quadrant];
		var (firstRow, firstColumn) = Landscape.QuadrantOrigin( quadrant );
		var vertices = new Vertex[size * size];
		Span<float> weights = stackalloc float[WorldMaterials.MaxLandLayers];

		for ( int i = 0; i < vertices.Length; i++ )
		{
			int row = firstRow + i / size, column = firstColumn + i % size;
			int index = row * Landscape.Size + column;
			weights.Clear();
			Landscape.Weigh( layers, i, weights );

			vertices[i] = new Vertex
			{
				Position = host.Units.ToPosition( new Vector3( column * Landscape.Spacing, row * Landscape.Spacing, Land.Heights[index] ) ),
				Normal = Units.ToDirection( Land.NormalAt( row, column ) ),
				// Textures' tops face north.
				TexCoord = new Vector2( column, -row ) * Tiles / (Landscape.Size - 1),
				Color = Land.Colors?[index] ?? Color32.White,
				WeightsA = new Vector4( weights[0], weights[1], weights[2], weights[3] ),
				WeightsB = new Vector4( weights[4], weights[5], weights[6], weights[7] ),
			};

			var normal = vertices[i].Normal;
			var east = Units.ToDirection( Vector3.Forward );
			var tangent = (east - normal * Vector3.Dot( normal, east )).Normal;
			vertices[i].Tangent = new Vector4( tangent, Vector3.Dot( Vector3.Cross( normal, tangent ), Units.ToDirection( Vector3.Right ) ) < 0 ? -1 : 1 );
		}

		var indices = new List<int>( (size - 1) * (size - 1) * 6 );
		for ( int row = 0; row < size - 1; row++ )
		{
			for ( int column = 0; column < size - 1; column++ )
			{
				int a = row * size + column, b = a + 1, c = a + size, d = c + 1;
				indices.AddRange( Landscape.IsFlipped( firstRow + row, firstColumn + column ) ? [a, b, c, b, d, c] : [a, b, d, a, d, c] );
			}
		}

		var textures = layers.Take( WorldMaterials.MaxLandLayers ).Select( x => host.LoadOrder.LandTextures.GetValueOrDefault( x.Texture ) ?? host.LoadOrder.LandTextures[0] ).ToArray();
		return new Quadrant( vertices, indices.ToArray(), textures );
	}

	/// <summary>The model, with collision, or null if there's nothing of it.</summary>
	/// <param name="name">The model's name.</param>
	public Model Build( string name )
	{
		if ( quadrants.Count == 0 )
			return null;

		var builder = Model.Builder.WithName( name );
		var materials = new List<Material>();
		for ( int i = 0; i < quadrants.Count; i++ )
		{
			var (vertices, indices, layers) = quadrants[i];
			var positions = vertices.Select( x => x.Position ).ToArray();

			if ( Graphics.IsAvailable )
			{
				var material = host.MaterialFor( WorldMaterials.DescribeLand( host, layers ) );
				materials.Add( material );
				var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( positions ) };
				mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
				mesh.CreateIndexBuffer( indices.Length, indices );
				builder.AddMesh( mesh );
			}

			builder.AddBody( 0, Surface.FindByName( host.LandSurfaceFor( MainMaterial( vertices, layers ) ) ) )
				.AddMesh( positions, indices.Select( x => (uint)x ).ToArray(), default );
		}

		var model = builder.Create();
		Dependencies.Keep( model, materials );
		return model;
	}

	/// <summary>What there's the most of in a quadrant.</summary>
	static string MainMaterial( Vertex[] vertices, IReadOnlyList<LandTexture> layers )
	{
		var sums = new float[layers.Count];
		foreach ( var vertex in vertices )
		{
			for ( int i = 0; i < sums.Length; i++ )
				sums[i] += i < 4 ? vertex.WeightsA[i] : vertex.WeightsB[i - 4];
		}
		return layers[Array.IndexOf( sums, sums.Max() )].Material;
	}
}
