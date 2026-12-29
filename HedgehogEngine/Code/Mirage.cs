using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace HedgehogEngine;

/// <summary>
/// The big-endian container Generations uses for .model, .material, .texset... A 0x18-byte header
/// ({ u32 size, u32 version, u32 dataSize, u32 root, u32 pointerTable, ... }) then data whose pointers are relative
/// to the root, and a table of where those pointers are: { u32 count, u32 offset[] }.
/// </summary>
readonly struct Mirage
{
	public readonly byte[] Data;
	public readonly int Version;
	public readonly int Root;

	/// <summary>
	/// Whether pointers are 8 bytes, aligned to 8: Sonic X Shadow Generations rebuilt its models, materials and
	/// terrain that way, with the same fields in the same order. Their upper half is always zero, which tells them apart.
	/// </summary>
	public readonly bool Wide;

	public Mirage( byte[] data )
	{
		if ( data.Length < 0x18 || (data[0] & 0x80) != 0 )
			throw new InvalidDataException( "Not a Generations-era Hedgehog Engine file." );
		Data = data;
		Version = I32( 4 );
		Root = I32( 12 );
		int table = I32( 16 );
		Wide = table > 0 && table + 8 <= data.Length && I32( table ) > 0 && I32( Root + I32( table + 4 ) ) == 0;
	}

	public int PointerSize => Wide ? 8 : 4;

	public int I32( int at ) => BinaryPrimitives.ReadInt32BigEndian( Data.AsSpan( at ) );
	public ushort U16( int at ) => BinaryPrimitives.ReadUInt16BigEndian( Data.AsSpan( at ) );
	public float F32( int at ) => BinaryPrimitives.ReadSingleBigEndian( Data.AsSpan( at ) );
	public Vector3 Vec3( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );
	public Vector4 Vec4( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );

	/// <summary>Follows the root-relative offset stored at <paramref name="at"/>.</summary>
	public int Ptr( int at ) => Root + I32( Wide ? at + 4 : at );

	/// <summary>The fields of the struct at <paramref name="at"/>, read in order: where each one sits depends on the pointer size.</summary>
	public Fields At( int at ) => new( this, at );

	public struct Fields( Mirage m, int at )
	{
		public int I32() => m.I32( (at += 4) - 4 );

		public int Ptr()
		{
			if ( m.Wide ) at = (at + 7) & ~7;
			return m.Ptr( (at += m.PointerSize) - m.PointerSize );
		}

		/// <summary>Steps over <paramref name="bytes"/> of other fields, and returns where they start.</summary>
		public int Skip( int bytes ) => (at += bytes) - bytes;
	}

	public string Str( int at ) => Encoding.ASCII.GetString( Data, at, Array.IndexOf( Data, (byte)0, at ) - at );
}
