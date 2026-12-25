using System;
using System.IO;
using System.Text;

namespace CallOfDuty2.Formats;

/// <summary>Walks through a file from start to end.</summary>
sealed class ByteReader
{
	readonly byte[] data;
	public int At { get; set; }

	public ByteReader( byte[] file, int start = 0 ) => (data, At) = (file, start);

	public int Left => data.Length - At;

	/// <summary>The next bytes, which have to be there.</summary>
	public ReadOnlySpan<byte> Take( int count )
	{
		if ( count < 0 || count > Left ) throw new InvalidDataException( "The file ends too early" );
		At += count;
		return data.AsSpan( At - count, count );
	}

	public byte U8() => Take( 1 )[0];
	public ushort U16() => BitConverter.ToUInt16( Take( 2 ) );
	public short I16() => BitConverter.ToInt16( Take( 2 ) );
	public int I32() => BitConverter.ToInt32( Take( 4 ) );
	public uint U32() => BitConverter.ToUInt32( Take( 4 ) );
	public float F32() => BitConverter.ToSingle( Take( 4 ) );
	public Vec3 Vec() => new( F32(), F32(), F32() );

	/// <summary>Text up to a zero.</summary>
	public string Text()
	{
		int length = data.AsSpan( At ).IndexOf( (byte)0 );
		if ( length < 0 ) throw new InvalidDataException( "A name has no end" );
		var text = Encoding.Latin1.GetString( data, At, length );
		At += length + 1;
		return text;
	}

	/// <summary>Text in a field that's always as long.</summary>
	public string Text( int size )
	{
		var field = Take( size );
		int length = field.IndexOf( (byte)0 );
		return Encoding.Latin1.GetString( length < 0 ? field : field[..length] );
	}

	/// <summary>Everything that the game compiled itself begins with the same number.</summary>
	public ByteReader Expect( int version )
	{
		if ( U16() is var found && found != version ) throw new InvalidDataException( $"Version {found} instead of {version}" );
		return this;
	}
}
