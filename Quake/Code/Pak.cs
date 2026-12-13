using System;
using System.Buffers.Binary;
using System.Text;

namespace Quake;

internal static class Pack
{
	internal static Dictionary<string, GameFiles.Entry> ReadDirectory( Stream stream, string path )
	{
		var entries = new Dictionary<string, GameFiles.Entry>( StringComparer.OrdinalIgnoreCase );
		if ( path.EndsWith( ".wad", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( stream.Length <= int.MaxValue ) ReadPictures( stream, 0, (int)stream.Length, entries );
			return entries;
		}
		Span<byte> header = stackalloc byte[12];
		stream.ReadExactly( header );
		int offset = Int( header[4..] ), length = Int( header[8..] );
		var archiveLength = stream.Length;
		if ( !header[..4].SequenceEqual( "PACK"u8 ) || !Fits( offset, length, archiveLength ) || length % 64 != 0 )
			throw new InvalidDataException( $"Invalid PAK directory in {path}" );

		stream.Position = offset;
		var directory = new byte[length];
		stream.ReadExactly( directory );
		entries.EnsureCapacity( length / 64 );
		for ( int i = 0; i < length; i += 64 )
		{
			var row = directory.AsSpan( i, 64 );
			var name = Name( row[..56] );
			int fileOffset = Int( row[56..] ), fileLength = Int( row[60..] );
			if ( !Fits( fileOffset, fileLength, archiveLength ) ) continue;

			entries[name] = new( stream, null, fileOffset, fileLength );
			if ( name.EndsWith( ".wad", StringComparison.OrdinalIgnoreCase ) )
				ReadPictures( stream, fileOffset, fileLength, entries );
		}
		return entries;
	}

	private static void ReadPictures( Stream stream, int wadOffset, int wadLength, Dictionary<string, GameFiles.Entry> entries )
	{
		if ( wadLength < 12 ) return;
		stream.Position = wadOffset;
		Span<byte> header = stackalloc byte[12];
		stream.ReadExactly( header );
		int count = Int( header[4..] ), directory = Int( header[8..] );
		if ( !header[..4].SequenceEqual( "WAD2"u8 ) || count < 0 || !Fits( directory, count * 32L, wadLength ) ) return;

		stream.Position = (long)wadOffset + directory;
		Span<byte> row = stackalloc byte[32];
		for ( int i = 0; i < count; i++ )
		{
			stream.ReadExactly( row );
			int offset = Int( row ), size = Int( row[4..] );
			if ( row[13] != 0 || !Fits( offset, size, wadLength ) || offset > int.MaxValue - wadOffset ) continue;
			var name = Name( row[16..] );
			if ( row[12] == 0x42 || (row[12] == 0x44 && size == 128 * 128 && name.Equals( "conchars", StringComparison.OrdinalIgnoreCase )) )
				entries[$"wad/{name}.lmp"] = new( stream, null, wadOffset + offset, size );
		}
	}

	private static bool Fits( int offset, long length, long total ) => offset >= 0 && length >= 0 && length <= total - offset;
	private static int Int( ReadOnlySpan<byte> bytes ) => BinaryPrimitives.ReadInt32LittleEndian( bytes );

	private static string Name( ReadOnlySpan<byte> bytes )
	{
		var end = bytes.IndexOf( (byte)0 );
		return Encoding.ASCII.GetString( end < 0 ? bytes : bytes[..end] );
	}
}
