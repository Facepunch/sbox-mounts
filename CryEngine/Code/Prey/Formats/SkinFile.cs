using System;
using System.IO;

namespace Prey.Formats;

// In here, so that these come before s&box's own types of the same names
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

/// <summary>The shape of a skin (.skinm), in metres. Its bones are numbered as in the .skin file beside it.</summary>
internal sealed class SkinFile
{
	public readonly record struct Part( int FirstIndex, int IndexCount, int FirstVertex, int VertexCount, int Material );

	public struct Vertex
	{
		public Vector3 Position, Normal, Tangent;
		/// <summary>Which way the bitangent goes: along the cross product of normal and tangent, or against it.</summary>
		public float Side;
		public Vector2 Uv;
		public ushort Bone0, Bone1, Bone2, Bone3;
		public byte Weight0, Weight1, Weight2, Weight3;
	}

	public Part[] Parts { get; private set; } = Array.Empty<Part>();
	public Vertex[] Vertices { get; private set; } = Array.Empty<Vertex>();
	public ushort[] Indices { get; private set; } = Array.Empty<ushort>();

	const int Positions = 0, Normals = 1, Uvs = 2, IndexStream = 5, Pairs = 6, Weights = 9, Tangents = 12, Packed = 15;

	public static SkinFile Read( byte[] data )
	{
		var file = new ChunkFile( data );
		var skin = new SkinFile();
		bool placed = false, framed = false;
		foreach ( var chunk in file.Chunks )
		{
			int at = chunk.Offset;
			if ( chunk.Type == ChunkFile.Subsets )
			{
				skin.Parts = new Part[file.I32( at + 4 )];
				for ( int i = 0; i < skin.Parts.Length; i++ )
				{
					int o = at + 16 + i * 36;
					skin.Parts[i] = new Part( file.I32( o ), file.I32( o + 4 ), file.I32( o + 8 ), file.I32( o + 12 ), file.I32( o + 16 ) );
				}
				continue;
			}

			if ( chunk.Type != ChunkFile.DataStream )
				continue;

			int type = file.I32( at + 4 ), count = file.I32( at + 8 ), size = file.I32( at + 12 );
			int from = at + 24;
			if ( type == IndexStream )
			{
				if ( size != 2 )
					throw new InvalidDataException( $"Indices of {size} bytes" );
				skin.Indices = new ushort[count];
				for ( int i = 0; i < count; i++ )
					skin.Indices[i] = file.U16( from + i * 2 );
				continue;
			}

			if ( type is not (Positions or Normals or Pairs or Uvs or Weights or Tangents or Packed) )
				continue;
			if ( skin.Vertices.Length == 0 )
				skin.Vertices = new Vertex[count];
			else if ( skin.Vertices.Length != count )
				throw new InvalidDataException( "Vertex data of different lengths" );

			for ( int i = 0; i < count; i++ )
			{
				int o = from + i * size;
				ref var vertex = ref skin.Vertices[i];
				switch ( type )
				{
					case Positions when size == 12:
						vertex.Position = new Vector3( file.F32( o ), file.F32( o + 4 ), file.F32( o + 8 ) );
						placed = true;
						break;

					case Positions or Packed:
						vertex.Position = new Vector3( file.F16( o ), file.F16( o + 2 ), file.F16( o + 4 ) );
						if ( type == Packed )
							vertex.Uv = new Vector2( file.F16( o + 12 ), file.F16( o + 14 ) );
						placed = true;
						break;

					// Solid parts have these two, and skins the one further down
					case Normals:
						vertex.Normal = new Vector3( file.F32( o ), file.F32( o + 4 ), file.F32( o + 8 ) );
						framed = true;
						break;

					case Pairs when size == 16:
						vertex.Tangent = new Vector3( file.I16( o ), file.I16( o + 2 ), file.I16( o + 4 ) ) / 32767f;
						vertex.Side = file.I16( o + 6 ) < 0 ? -1 : 1;
						break;

					case Uvs:
						vertex.Uv = new Vector2( file.F32( o ), file.F32( o + 4 ) );
						break;

					case Weights:
						(vertex.Bone0, vertex.Bone1, vertex.Bone2, vertex.Bone3) = (file.U16( o ), file.U16( o + 2 ), file.U16( o + 4 ), file.U16( o + 6 ));
						(vertex.Weight0, vertex.Weight1, vertex.Weight2, vertex.Weight3) = (data[o + 8], data[o + 9], data[o + 10], data[o + 11]);
						break;

					case Tangents:
						var q = new Quaternion( file.I16( o ) / 32767f, file.I16( o + 2 ) / 32767f, file.I16( o + 4 ) / 32767f, file.I16( o + 6 ) / 32767f );
						float side = q.W < 0 ? -1 : 1;
						q = Quaternion.Normalize( q );
						vertex.Tangent = Vector3.Transform( Vector3.UnitX, q );
						vertex.Normal = Vector3.Transform( Vector3.UnitZ, q ) * side;
						vertex.Side = side;
						framed = true;
						break;
				}
			}
		}

		if ( !placed || !framed || skin.Parts.Length == 0 )
			throw new InvalidDataException( "A skin without vertices" );
		return skin;
	}
}
