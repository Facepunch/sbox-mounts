using System;

namespace EvolutionEngine.Formats;

/// <summary>A static model. H. describes it, B. has its collision and coarsest geometry, and F. the remaining geometry.</summary>
internal sealed class ModelData
{
	public const int LodCount = 5;
	public const int VertexSize = 24;

	public readonly record struct Part( int[] LodStarts, int[] LodCounts );

	public Vector3 BoundsMin { get; private init; }
	public Vector3 BoundsMax { get; private init; }
	public List<Part> Parts { get; private init; }
	public List<CollisionShape> Collision { get; private init; }
	/// <summary>One material name per part, relative to the model's folder.</summary>
	public List<string> Materials { get; private init; }
	public byte[] Vertices { get; private init; }
	public int[] Indices { get; private init; }

	/// <summary>The largest coordinate on each axis, which the 16-bit positions are relative to.</summary>
	public Vector3 Scale => new( MathF.Max( MathF.Abs( BoundsMin.x ), MathF.Abs( BoundsMax.x ) ), MathF.Max( MathF.Abs( BoundsMin.y ), MathF.Abs( BoundsMax.y ) ), MathF.Max( MathF.Abs( BoundsMin.z ), MathF.Abs( BoundsMax.z ) ) );

	public static ModelData Read( ReadOnlySpan<byte> header, ReadOnlySpan<byte> body, ReadOnlySpan<byte> full )
	{
		var reader = new AssetReader( header );
		var asset = AssetHeader.Read( ref reader );
		if ( asset.Type != AssetType.StaticModel ) throw new NotSupportedException( $"Model type {asset.Type} is not supported" );
		reader.Skip( 48 );
		SkipPhysicsReference( ref reader );
		reader.Skip( 40 );
		var min = ReadVector( ref reader );
		var max = ReadVector( ref reader );
		int vertexCount = reader.Int32(), indexCount = reader.Int32(), morphCount = reader.Int32();
		reader.Skip( 4 + 34 );
		int bodyVertices = reader.Int32(), bodyIndices = reader.Int32();
		if ( bodyVertices == 0 && bodyIndices == 0 && full.IsEmpty ) (bodyVertices, bodyIndices) = (vertexCount, indexCount);
		reader.Skip( 61 );

		var parts = new List<Part>();
		for ( int i = reader.Count( 32 ); i > 0; i-- )
		{
			reader.Skip( 32 ); // bounds
			reader.String();
			var starts = new int[LodCount];
			var counts = new int[LodCount];
			for ( int lod = 0; lod < LodCount; lod++ ) starts[lod] = reader.Int32();
			for ( int lod = 0; lod < LodCount; lod++ ) counts[lod] = reader.Int32();
			reader.Skip( 32 );
			reader.String();
			reader.Skip( 16 );
			parts.Add( new( starts, counts ) );
		}
		reader.Skip( reader.Count( 2 ) * 2 );
		SkipPhysicsReference( ref reader );

		int collisionSize = 0;
		var collision = new List<CollisionShape>();
		for ( int i = reader.Count( 80 ); i > 0; i-- )
		{
			collision.Add( CollisionShape.ReadHeader( ref reader ) );
			collisionSize += collision[^1].DataSize;
		}

		int fullVertices = vertexCount - bodyVertices, fullIndices = indexCount - bodyIndices;
		int vertexStart = collisionSize + 2;
		int indexStart = vertexStart + bodyVertices * VertexSize;
		if ( body.Length != indexStart + bodyIndices * 2 || full.Length != fullVertices * VertexSize + fullIndices * 2 )
			throw new InvalidDataException( morphCount > 0 ? "Models with morphs are not supported" : "Model data does not fit its header" );

		int shapeStart = 0;
		foreach ( var shape in collision )
		{
			shape.ReadData( body.Slice( shapeStart, shape.DataSize ) );
			shapeStart += shape.DataSize;
		}

		var indices = new int[indexCount];
		ReadIndices( body[indexStart..], indices.AsSpan( 0, bodyIndices ), vertexCount );
		ReadIndices( full[(fullVertices * VertexSize)..], indices.AsSpan( bodyIndices ), vertexCount );
		return new()
		{
			BoundsMin = min,
			BoundsMax = max,
			Parts = parts,
			Collision = collision,
			Materials = ReadMaterials( asset.Attributes ),
			Vertices = [.. body[vertexStart..indexStart], .. full[..(fullVertices * VertexSize)]],
			Indices = indices
		};
	}

	internal static void ReadIndices( ReadOnlySpan<byte> src, Span<int> dst, int vertexCount )
	{
		for ( int i = 0; i < dst.Length; i++ )
		{
			dst[i] = src[i * 2] | src[i * 2 + 1] << 8;
			if ( dst[i] >= vertexCount ) throw new InvalidDataException( "Model index out of range" );
		}
	}

	internal static List<string> ReadMaterials( string attributes )
	{
		const string key = "Materials={";
		int start = attributes.IndexOf( key, StringComparison.Ordinal );
		if ( start < 0 ) return [];
		var list = attributes[(start + key.Length)..];
		int end = list.IndexOf( '}' );
		if ( end >= 0 ) list = list[..end];
		return [.. list.Split( [',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ).Select( x => x.Trim( '"' ) )];
	}

	internal static void SkipPhysicsReference( ref AssetReader reader )
	{
		int a = reader.Int32(), b = reader.Int32();
		if ( a == 8 || b == 8 ) reader.Skip( 2 );
		reader.String();
	}

	internal static Vector3 ReadVector( ref AssetReader reader )
	{
		var vector = new Vector3( reader.Single(), reader.Single(), reader.Single() );
		reader.Skip( 4 );
		return vector;
	}
}
