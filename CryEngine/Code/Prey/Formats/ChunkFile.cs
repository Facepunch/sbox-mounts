using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Prey.Formats;

/// <summary>A CryEngine file made of numbered chunks: models (.chr, .skinm) and animations (.caf).</summary>
internal sealed class ChunkFile
{
	public readonly record struct Chunk( int Type, int Version, int Id, int Size, int Offset );

	public const int Mesh = 0x1000, CompiledBones = 0x2000, DataStream = 0x1016, Subsets = 0x1017, MotionParameters = 0x3002, Controller = 0x100D;

	public byte[] Data { get; }
	public List<Chunk> Chunks { get; } = new();

	public ChunkFile( byte[] data )
	{
		Data = data;
		if ( data.Length < 16 || !data.AsSpan( 0, 4 ).SequenceEqual( "CrCh"u8 ) || U32( 4 ) != 0x746 )
			throw new InvalidDataException( "Not a chunk file this knows" );

		int count = I32( 8 ), table = I32( 12 );
		for ( int i = 0; i < count; i++ )
		{
			int at = table + i * 16;
			Chunks.Add( new Chunk( U16( at ), U16( at + 2 ), I32( at + 4 ), I32( at + 8 ), I32( at + 12 ) ) );
		}
	}

	public ushort U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( Data.AsSpan( at ) );
	public short I16( int at ) => BinaryPrimitives.ReadInt16LittleEndian( Data.AsSpan( at ) );
	public uint U32( int at ) => BinaryPrimitives.ReadUInt32LittleEndian( Data.AsSpan( at ) );
	public int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( at ) );
	public ulong U64( int at ) => BinaryPrimitives.ReadUInt64LittleEndian( Data.AsSpan( at ) );
	public float F32( int at ) => BinaryPrimitives.ReadSingleLittleEndian( Data.AsSpan( at ) );
	public float F16( int at ) => (float)BinaryPrimitives.ReadHalfLittleEndian( Data.AsSpan( at ) );
}
