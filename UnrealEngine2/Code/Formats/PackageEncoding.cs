using System;
using System.IO;
using System.Text;

namespace UnrealEngine2.Formats;

internal static class PackageEncoding
{
	// Unreal compact indices use six value bits in the signed first byte, then seven per byte.
	public static int ReadIndex( this BinaryReader reader )
	{
		int first = reader.ReadByte();
		if ( (first & 64) == 0 ) return first < 128 ? first : -(first & 63);
		return ReadContinuedIndex( reader, first );
	}

	static int ReadContinuedIndex( BinaryReader reader, int first )
	{
		long value = first & 63;
		for ( int shift = 6; ; shift += 7 )
		{
			int part = reader.ReadByte();
			value |= (long)(part & 127) << shift;
			if ( (part & 128) == 0 ) break;
			if ( shift == 27 ) throw new InvalidDataException( "Invalid compact index." );
		}
		return checked((int)((first & 128) == 0 ? value : -value));
	}

	public static string ReadName( this BinaryReader reader ) => ReadText( reader, 65536 );

	public static string ReadText( this BinaryReader reader, long maximumBytes, bool includesTerminator = true )
	{
		int length = reader.ReadIndex();
		bool wide = length < 0;
		if ( !includesTerminator ) length = checked(length + (wide ? -1 : 1));
		int bytes = wide ? checked(-length * 2) : length;
		if ( bytes < 1 || bytes > maximumBytes ) throw new InvalidDataException( "Invalid package string length." );
		Span<byte> data = bytes <= 256 ? stackalloc byte[bytes] : new byte[bytes];
		reader.BaseStream.ReadExactly( data );
		if ( data[^1] != 0 || (wide && data[^2] != 0) )
			throw new InvalidDataException( "Incomplete package string." );
		return wide ? Encoding.Unicode.GetString( data[..^2] ) : Encoding.Latin1.GetString( data[..^1] );
	}
}
