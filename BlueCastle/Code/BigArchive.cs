using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace BlueCastle;

internal readonly record struct Entry( int Offset, int Size, int Length, bool Compressed )
{
	// Uncompressed entries can use a slice of the containing byte array.
	internal ReadOnlySpan<byte> View( byte[] data )
	{
		if ( Compressed ) throw new InvalidDataException( "Unexpected nested compression" );
		return data.AsSpan( Offset, Length );
	}

	internal byte[] Read( Stream stream )
	{
		stream.Position = Offset;
		var block = new byte[Size];
		stream.ReadExactly( block );
		if ( !Compressed ) return block;

		// A BIG compressed block starts with a big-endian unpacked size
		// followed by a zlib stream.
		if ( Size < 10 || (block[0] << 24 | block[1] << 16 | block[2] << 8 | block[3]) != Length )
			throw new InvalidDataException( "Invalid BIG block header" );

		using var input = new MemoryStream( block, 6, Size - 6, false );
		using var inflater = new DeflateStream( input, CompressionMode.Decompress );
		var data = new byte[Length];
		inflater.ReadExactly( data );
		return data;
	}
}

internal static class BigArchive
{
	internal const string Filename = "data/streamedassets.big";

	internal static Dictionary<string, Entry> Open( Stream stream ) => Open( stream, stream.Length, 0, out _ );

	internal static Dictionary<string, Entry> Open( Stream stream, long length, int origin, out int size )
	{
		var header = new byte[24];
		stream.ReadExactly( header );
		size = BitConverter.ToInt32( header, 4 );
		if ( size is < 24 or > 4194304 || size > length )
			throw new InvalidDataException( "Invalid streamed asset header" );

		Array.Resize( ref header, size );
		stream.ReadExactly( header.AsSpan( 24 ) );
		return Directory( header, length, origin );
	}

	internal static Dictionary<string, Entry> Open( byte[] data ) => Directory( data, data.Length, 0 );

	internal static Dictionary<string, Entry> Open( byte[] data, Entry nested )
		=> Directory( nested.View( data ), nested.Length, nested.Offset );

	static Dictionary<string, Entry> Directory( ReadOnlySpan<byte> data, long length, int origin )
	{
		if ( data.Length < 24 || BitConverter.ToUInt32( data ) != 0x03040506 )
			throw new InvalidDataException( "Not a BIG archive" );

		int header = BitConverter.ToInt32( data[4..] );
		int count = BitConverter.ToInt32( data[12..] );
		int start = BitConverter.ToInt32( data[16..] );
		if ( header < 24 || header > data.Length || count is < 0 or > 65536 ||
			start < 24 || start + count * 28L > header )
			throw new InvalidDataException( "Invalid BIG directory" );

		var entries = new Dictionary<string, Entry>( count, StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < count; ++i )
		{
			var row = data.Slice( start + i * 28, 28 );
			int name = BitConverter.ToInt32( row );
			int size = BitConverter.ToInt32( row[8..] );
			int raw = BitConverter.ToInt32( row[12..] );
			int offset = BitConverter.ToInt32( row[16..] );
			int codec = BitConverter.ToInt32( row[24..] );
			if ( name < 0 || name >= header || size is < 0 or > 33554432 || raw is < 0 or > 67108864 ||
				offset < header || offset > length - size || codec is not (0 or 1) || (codec == 0 && raw != size) )
				throw new InvalidDataException( "Invalid BIG entry" );

			var text = data[name..header];
			int end = text.IndexOf( (byte)0 );
			if ( end is <= 0 or > 512 ) throw new InvalidDataException( "Invalid BIG name" );

			entries[Encoding.ASCII.GetString( text[..end] )] = new Entry( checked(origin + offset), size, raw, codec == 1 );
		}

		return entries;
	}
}
