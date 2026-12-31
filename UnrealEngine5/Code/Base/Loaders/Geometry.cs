using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace UnrealEngine5;

internal static class Geometry
{
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.Color] public Color32 Color;
	}

	[StructLayout( LayoutKind.Sequential )]
	struct SkinnedVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 UV;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	public static Mesh Create( MeshData.Lod lod, MeshData.Section section, MeshData.Bone[] bones, Material material )
	{
		var mesh = new Mesh( material );
		var bounds = BBox.FromPositionAndSize( Position( lod, section.FirstVertex ), 0 );
		if ( section.Bones is null )
		{
			using var buffer = new PooledBuffer<Vertex>();
			var vertices = buffer.Rent( section.VertexCount );
			for ( int j = 0; j < section.VertexCount; j++ )
			{
				vertices[j] = Read( lod, section.FirstVertex + j );
				bounds = bounds.AddPoint( vertices[j].Position );
			}
			mesh.CreateVertexBuffer( section.VertexCount, buffer.Span );
		}
		else
		{
			using var buffer = new PooledBuffer<SkinnedVertex>();
			var vertices = buffer.Rent( section.VertexCount );
			for ( int j = 0; j < section.VertexCount; j++ )
			{
				int index = section.FirstVertex + j;
				var v = Read( lod, index );
				bounds = bounds.AddPoint( v.Position );
				ref var vertex = ref vertices[j];
				vertex.Position = v.Position;
				vertex.Normal = v.Normal;
				vertex.Tangent = v.Tangent;
				vertex.UV = v.UV;
				vertex.Color = v.Color;
				Skin( lod, section, index, bones, ref vertex );
			}
			mesh.CreateVertexBuffer( section.VertexCount, buffer.Span );
			if ( lod.Morphs is not null )
			{
				using var deltas = new PooledBuffer<MorphDelta>();
				foreach ( var (name, morph) in lod.Morphs )
				{
					var local = deltas.Rent( morph.Length );
					int count = 0;
					foreach ( var delta in morph )
					{
						int index = delta.VertexIndex - section.FirstVertex;
						if ( (uint)index < section.VertexCount )
							local[count++] = delta with { VertexIndex = index };
					}
					if ( count > 0 ) mesh.AddMorph( name, local.AsSpan( 0, count ) );
				}
			}
		}
		mesh.Bounds = bounds;
		using var indices = new PooledBuffer<int>();
		indices.Rent( checked(section.Triangles * 3) );
		ReadIndices( lod, section, indices.Span );
		mesh.CreateIndexBuffer( indices.Span.Length, indices.Span );
		return mesh;
	}

	public static Vector3 Position( MeshData.Lod lod, int index )
	{
		var v = lod.Positions.Span[(12 * index)..];
		return new Vector3( BinaryPrimitives.ReadSingleLittleEndian( v ), -BinaryPrimitives.ReadSingleLittleEndian( v[4..] ),
			BinaryPrimitives.ReadSingleLittleEndian( v[8..] ) ) / 2.54f;
	}

	static Vertex Read( MeshData.Lod lod, int i )
	{
		int size = lod.PreciseTangents ? 8 : 4;
		var vectors = lod.Tangents.Span[(i * size * 2)..];
		var tangent = Unpack( vectors, size );
		var normal = Unpack( vectors[size..], size );
		var uv = lod.UVs.Span[(i * lod.Channels * (lod.FloatUVs ? 8 : 4))..];
		var color = Color32.White;
		if ( !lod.Colors.IsEmpty )
		{
			var bgra = lod.Colors.Span[(i * 4)..];
			color = new( bgra[2], bgra[1], bgra[0], bgra[3] );
		}
		return new Vertex
		{
			Position = Position( lod, i ),
			Normal = (Vector3)normal,
			Tangent = new( tangent.x, tangent.y, tangent.z, -normal.w ),
			UV = lod.FloatUVs
				? new( BinaryPrimitives.ReadSingleLittleEndian( uv ), BinaryPrimitives.ReadSingleLittleEndian( uv[4..] ) )
				: new( (float)BinaryPrimitives.ReadHalfLittleEndian( uv ), (float)BinaryPrimitives.ReadHalfLittleEndian( uv[2..] ) ),
			Color = color
		};
	}

	static Vector4 Unpack( ReadOnlySpan<byte> v, int size )
	{
		if ( size == 4 )
			return new Vector4( (sbyte)v[0], -(sbyte)v[1], (sbyte)v[2], (sbyte)v[3] ) / 127f;

		return new Vector4( BinaryPrimitives.ReadInt16LittleEndian( v ), -BinaryPrimitives.ReadInt16LittleEndian( v[2..] ),
			BinaryPrimitives.ReadInt16LittleEndian( v[4..] ), BinaryPrimitives.ReadInt16LittleEndian( v[6..] ) ) / 32767f;
	}

	public static void ReadIndices( MeshData.Lod lod, MeshData.Section section, Span<int> indices )
	{
		int stride = lod.IndexSize;
		var bytes = lod.Indices.Span[(section.FirstIndex * stride)..];
		for ( int i = 0; i < indices.Length; i++ )
		{
			int index = stride == 2 ? BinaryPrimitives.ReadUInt16LittleEndian( bytes ) : BinaryPrimitives.ReadInt32LittleEndian( bytes );
			index -= section.FirstVertex;
			if ( (uint)index >= section.VertexCount ) throw new InvalidDataException( "Invalid section index." );
			indices[i] = index;
			bytes = bytes[stride..];
		}
		// Reflecting Y already converts Unreal's clockwise winding.
	}

	// ModelBuilder consumes four influences. Retain the strongest and normalize to exactly 255.
	static void Skin( MeshData.Lod lod, MeshData.Section section, int i, MeshData.Bone[] bones, ref SkinnedVertex vertex )
	{
		int count = lod.Influences;
		var ids = lod.Weights.Span.Slice( i * count * 2, count );
		var values = lod.Weights.Span.Slice( i * count * 2 + count, count );
		Span<byte> mapped = stackalloc byte[4];
		Span<byte> w = stackalloc byte[4];
		for ( int j = 0; j < 4; j++ )
		{
			w[j] = values[j];
			mapped[j] = w[j] == 0 ? (byte)0 : checked((byte)section.Bones[ids[j]]);
		}
		for ( int j = 4; j < count; j++ )
		{
			if ( values[j] == 0 ) continue;
			int least = 0;
			for ( int k = 1; k < 4; k++ )
				if ( w[k] < w[least] ) least = k;
			if ( values[j] <= w[least] ) continue;
			w[least] = values[j];
			mapped[least] = checked((byte)section.Bones[ids[j]]);
		}

		int total = w[0] + w[1] + w[2] + w[3];
		if ( total != 255 )
		{
			int sum = 0, previous = 0;
			for ( int j = 0; j < 4; j++ )
			{
				sum += w[j];
				int next = (sum * 255 + total / 2) / total;
				w[j] = (byte)(next - previous);
				previous = next;
			}
		}
		for ( int j = 0; j < 4; j++ )
		{
			if ( w[j] == 0 ) continue;
			ref var bone = ref bones[mapped[j]];
			bone.Bounds = bone.Bounds.AddPoint( bone.Bind.PointToLocal( vertex.Position ) );
		}
		vertex.Bones = new( mapped[0], mapped[1], mapped[2], mapped[3] );
		vertex.Weights = new( w[0], w[1], w[2], w[3] );
	}
}
