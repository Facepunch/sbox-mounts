using System;
using System.Buffers.Binary;
using System.IO;

namespace UnrealEngine4.Formats;

public ref struct UeReader
{
	readonly ReadOnlySpan<byte> _data;
	readonly string _context;
	readonly string[] _names;
	public int Cursor;

	public UeReader( ReadOnlySpan<byte> data, string[] names, string context, int cursor = 0 )
	{
		_data = data;
		_names = names;
		_context = context;
		Cursor = cursor;
	}

	public int Remaining => _data.Length - Cursor;
	public ReadOnlySpan<byte> Data => _data;

	public void Expect( int count, string what )
	{
		if ( count < 0 || Cursor < 0 || Cursor + count > _data.Length )
			throw new InvalidDataException( $"Truncated {what} in {_context} at offset {Cursor} (need {count}, have {Remaining})" );
	}

	public void Skip( int count, string what )
	{
		Expect( count, what );
		Cursor += count;
	}

	public byte ReadByte( string what = "byte" )
	{
		Expect( 1, what );
		return _data[Cursor++];
	}

	public ushort ReadUInt16( string what = "uint16" )
	{
		Expect( 2, what );
		var value = BinaryPrimitives.ReadUInt16LittleEndian( _data[Cursor..] );
		Cursor += 2;
		return value;
	}

	public short ReadInt16( string what = "int16" ) => (short)ReadUInt16( what );

	public uint ReadUInt32( string what = "uint32" )
	{
		Expect( 4, what );
		var value = BinaryPrimitives.ReadUInt32LittleEndian( _data[Cursor..] );
		Cursor += 4;
		return value;
	}

	public int ReadInt( string what = "int32" ) => unchecked( (int)ReadUInt32( what ) );

	public bool ReadBool( string what = "bool" ) => ReadInt( what ) != 0;

	public float ReadSingle( string what = "float" )
	{
		Expect( 4, what );
		var value = BinaryPrimitives.ReadSingleLittleEndian( _data[Cursor..] );
		Cursor += 4;
		return value;
	}

	public UeVector3 ReadVector( string what = "vector" ) => new( ReadSingle( what ), ReadSingle( what ), ReadSingle( what ) );

	public UeQuaternion ReadQuaternion( string what = "quaternion" ) => new( ReadSingle( what ), ReadSingle( what ), ReadSingle( what ), ReadSingle( what ) );

	public UeTransform ReadTransform( string what = "transform" ) => new()
	{
		Rotation = ReadQuaternion( what ),
		Translation = ReadVector( what ),
		Scale = ReadVector( what )
	};

	public string ReadFName( string what = "FName" )
	{
		Expect( 8, what );
		var index = ReadInt( $"{what} index" );
		var number = ReadInt( $"{what} number" );
		if ( index < 0 || index >= _names.Length )
			throw new InvalidDataException( $"FName index {index} out of range in {_context}" );
		var text = _names[index];
		return number == 0 ? text : $"{text}_{number - 1}";
	}

	public int ReadCount( string what, int max = 10_000_000 )
	{
		var count = ReadInt( what );
		if ( count < 0 || count > max ) throw new InvalidDataException( $"Invalid {what} count {count} in {_context}" );
		return count;
	}

	/// <summary>Reads a bulk-serialized TArray: int32 element size, int32 element count, then raw element bytes.</summary>
	public (int ElementSize, int ElementCount, int DataStart) ReadBulk( string what, int maxBytes = int.MaxValue )
	{
		var elemSize = ReadInt( $"{what} element size" );
		var elemCount = ReadInt( $"{what} element count" );
		if ( elemSize < 0 || elemCount < 0 )
			throw new InvalidDataException( $"Negative {what} bulk size in {_context}" );
		var bytes = checked( (long)elemSize * elemCount );
		if ( bytes > maxBytes || bytes > int.MaxValue ) throw new InvalidDataException( $"Oversized {what} bulk array in {_context}" );
		Expect( (int)bytes, what );
		var start = Cursor;
		Cursor += (int)bytes;
		return (elemSize, elemCount, start);
	}

	public void SkipBulk( string what )
	{
		var elemSize = ReadInt( $"{what} element size" );
		var elemCount = ReadInt( $"{what} element count" );
		if ( elemSize < 0 || elemCount < 0 ) throw new InvalidDataException( $"Negative {what} bulk size in {_context}" );
		var bytes = checked( (long)elemSize * elemCount );
		if ( bytes > int.MaxValue ) throw new InvalidDataException( $"Oversized {what} bulk array in {_context}" );
		Skip( (int)bytes, what );
	}

	public void SkipObjectGuid()
	{
		Expect( 4, "object GUID flag" );
		if ( ReadInt( "object GUID flag" ) != 0 ) Skip( 16, "object GUID" );
	}
}
