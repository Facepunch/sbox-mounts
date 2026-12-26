using System.Numerics;

namespace Unity;

/// <summary>A terrain layer (class 1953259897): the textures, tiling and colour remap for one splat channel.</summary>
internal sealed class TerrainLayerData
{
	public ObjectRef Diffuse { get; }
	public ObjectRef Normal { get; }
	public Vector2 TileSize { get; }
	public Vector2 TileOffset { get; }
	public float NormalScale { get; }
	public Vector3 DiffuseMin { get; }
	public Vector3 DiffuseMax { get; }

	public TerrainLayerData( ObjectRef asset )
	{
		var reader = asset.Open();
		reader.SkipBytes(); // name
		Diffuse = reader.Reference();
		Normal = reader.Reference();
		reader.Reference(); // mask map
		TileSize = reader.Vector2();
		TileOffset = reader.Vector2();
		reader.Skip( 16 + 4 + 4 ); // specular, metallic, smoothness
		NormalScale = reader.Single();
		DiffuseMin = reader.Vector3();
		DiffuseMax = reader.Vector3();
	}
}

/// <summary>Unity terrain heightmap and layer references (class 156).</summary>
internal sealed class TerrainDataInfo
{
	public ObjectRef[] Layers { get; }
	public ObjectRef AlphaTexture { get; }
	public int SplatResolution { get; }
	public int Resolution { get; }
	/// <summary>Metres per height cell in X, height in metres, metres per height cell in Z.</summary>
	public Vector3 Scale { get; }
	public ushort[] Heights { get; }
	/// <summary>Hole map samples: 0 cuts the terrain away, 255 keeps it.</summary>
	public byte[] Holes { get; }
	public int HoleResolution { get; }

	public float Width => Scale.x * (Resolution - 1);
	public float Depth => Scale.z * (Resolution - 1);

	public TerrainDataInfo( ObjectRef asset )
	{
		var reader = asset.Open();
		reader.SkipBytes(); // name
		Layers = reader.References();
		var alphaTextures = reader.References();
		AlphaTexture = alphaTextures.Length > 0 ? alphaTextures[0] : default;
		SplatResolution = reader.Int32();
		reader.Skip( 4 ); // base map resolution

		// The detail database only holds fixed values and vectors when there are no grass, details or trees.
		if ( reader.Count() > 0 ) throw new NotSupportedException( "Terrain patches are not supported." );
		if ( reader.Count() > 0 ) throw new NotSupportedException( "Terrain detail prototypes are not supported." );
		reader.Skip( 4 + 4 + 16 + 12 ); // patch count, patch samples, waving grass tint, strength, amount, speed
		if ( reader.Count() > 0 ) throw new NotSupportedException( "Terrain trees are not supported." );
		if ( reader.Count() > 0 ) throw new NotSupportedException( "Terrain tree prototypes are not supported." );
		if ( reader.Count() > 0 ) throw new NotSupportedException( "Terrain preload atlas data is not supported." );
		reader.Skip( 3 * 12 ); // default shaders

		int count = reader.Count( 2 );
		Heights = new ushort[count];
		for ( int i = 0; i < count; i++ ) Heights[i] = reader.UInt16();
		reader.Align();
		Holes = reader.Bytes().ToArray();
		int holeRes = Holes.Length > 0 ? (int)MathF.Round( MathF.Sqrt( Holes.Length ) ) : 0;
		HoleResolution = holeRes * holeRes == Holes.Length ? holeRes : 0;
		reader.SkipBytes(); // holes LOD
		reader.Bool();
		reader.Align(); // holes texture compression
		reader.SkipArray( 4 ); // precomputed error
		reader.SkipArray( 4 ); // min/max patch heights
		Resolution = reader.Int32();
		reader.Skip( 4 ); // levels
		Scale = reader.Vector3();
		if ( count != Resolution * Resolution ) throw new InvalidDataException( "Invalid Unity terrain heightmap." );
	}

	/// <summary>Heights are 16-bit samples where 0..32766 maps to 0..1 of the terrain's height.</summary>
	public const float HeightScale = 32766f;

	public float Height( int x, int z ) => Heights[z * Resolution + x] / HeightScale * Scale.y;

	public bool IsHole( int x, int z ) =>
		HoleResolution > 0 && x >= 0 && z >= 0 && x < HoleResolution && z < HoleResolution
		&& Holes[z * HoleResolution + x] < 128;
}
