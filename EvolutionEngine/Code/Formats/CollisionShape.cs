using System;

namespace EvolutionEngine.Formats;

internal enum CollisionType
{
	Empty,
	Sphere,
	Capsule,
	Box,
	Convex = 5,
	Mesh = 6
}

/// <summary>A PhysX shape. Convex and triangle meshes are stored cooked, in the model's space.</summary>
internal sealed class CollisionShape
{
	public CollisionType Type { get; private init; }
	public Vector3 Position { get; private init; }
	/// <summary>Rotation as a quaternion.</summary>
	public Vector4 Rotation { get; private init; }
	public float Radius { get; private init; }
	/// <summary>Half the distance between the ends of a capsule, which lies along the x axis.</summary>
	public float HalfHeight { get; private init; }
	public Vector3 HalfExtents { get; private init; }
	/// <summary>Size of the cooked data.</summary>
	public int DataSize { get; private init; }

	public List<Vector3> Vertices { get; } = [];
	public List<int> Indices { get; } = [];

	public static CollisionShape ReadHeader( ref AssetReader reader )
	{
		var type = (CollisionType)reader.Int32();
		var pose = new AssetReader( reader.Bytes( (int)type switch { 1 => 76, 7 => 96, _ => 80 } ) );
		reader.Skip( type is CollisionType.Empty or CollisionType.Capsule or CollisionType.Box ? 36 : 40 );
		int dataSize = reader.Int32();
		reader.Skip( 8 );
		if ( dataSize < 0 ) throw new InvalidDataException( "Bad collision size" );

		var position = new Vector3( pose.Single(), pose.Single(), pose.Single() );
		pose.Skip( 4 );
		return new()
		{
			Type = type,
			Position = position,
			Rotation = new Vector4( pose.Single(), pose.Single(), pose.Single(), pose.Single() ),
			Radius = pose.Single(),
			HalfHeight = pose.Single(),
			HalfExtents = new Vector3( pose.Single(), pose.Single(), pose.Single() ),
			DataSize = dataSize
		};
	}

	public void ReadData( ReadOnlySpan<byte> data )
	{
		if ( Type is not (CollisionType.Convex or CollisionType.Mesh) ) return;
		var reader = new AssetReader( data );
		if ( !reader.Bytes( 8 ).SequenceEqual( Type == CollisionType.Mesh ? "NXS\u0001MESH"u8 : "NXS\u0001CVXM"u8 ) ) throw new InvalidDataException( "Unknown collision data" );
		if ( Type == CollisionType.Convex )
		{
			reader.Skip( 20 );
			int count = reader.Count( 12 );
			reader.Skip( 12 );
			ReadVertices( ref reader, count );
			return;
		}

		reader.Skip( 8 );
		int flags = reader.Int32();
		int vertexCount = reader.Count( 12 ), triangleCount = reader.Count( 3 );
		ReadVertices( ref reader, vertexCount );
		for ( int i = 0; i < triangleCount * 3; i++ )
		{
			int index = (flags & 4) != 0 ? reader.Byte() : (flags & 8) != 0 ? reader.UInt16() : reader.Int32();
			if ( (uint)index >= vertexCount ) throw new InvalidDataException( "Collision index out of range" );
			Indices.Add( index );
		}
	}

	void ReadVertices( ref AssetReader reader, int count )
	{
		for ( ; count > 0; count-- ) Vertices.Add( new Vector3( reader.Single(), reader.Single(), reader.Single() ) );
	}
}
