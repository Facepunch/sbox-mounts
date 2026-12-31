using System;
using System.Buffers.Binary;

namespace Mgs2Tanker.Formats;

/// <summary>Bounds-checked reader over a byte span. Every out-of-range read throws FormatException.</summary>
public ref struct BinaryCursor
{
	readonly ReadOnlySpan<byte> _data;
	readonly string _fmt;
	public bool BigEndian;
	public int Position { get; private set; }
	public int Length => _data.Length;

	public BinaryCursor( ReadOnlySpan<byte> data, string fmt, bool bigEndian = false )
	{
		_data = data; _fmt = fmt; BigEndian = bigEndian; Position = 0;
	}

	ReadOnlySpan<byte> Take( int n )
	{
		if ( n < 0 || Position < 0 || (long)Position + n > _data.Length )
			throw new FormatException( $"{_fmt}: read past end at 0x{Position:x} (+{n}, length 0x{_data.Length:x})" );
		var s = _data.Slice( Position, n );
		Position += n;
		return s;
	}

	public void Seek( int offset )
	{
		if ( offset < 0 || offset > _data.Length ) throw new FormatException( $"{_fmt}: seek to 0x{offset:x} outside 0x{_data.Length:x}" );
		Position = offset;
	}

	public ReadOnlySpan<byte> Slice( int offset, int length )
	{
		if ( offset < 0 || length < 0 || (long)offset + length > _data.Length )
			throw new FormatException( $"{_fmt}: slice 0x{offset:x}+0x{length:x} outside 0x{_data.Length:x}" );
		return _data.Slice( offset, length );
	}

	public byte U8() => Take( 1 )[0];
	public ushort U16() => BigEndian ? BinaryPrimitives.ReadUInt16BigEndian( Take( 2 ) ) : BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
	public short I16() => (short)U16();
	public uint U32() => BigEndian ? BinaryPrimitives.ReadUInt32BigEndian( Take( 4 ) ) : BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) );
	public int I32() => (int)U32();
	public float F32() => BitConverter.Int32BitsToSingle( I32() );
	public ReadOnlySpan<byte> Bytes( int n ) => Take( n );
}
