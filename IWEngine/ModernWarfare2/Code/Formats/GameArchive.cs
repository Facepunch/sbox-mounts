using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ModernWarfareTwo.Formats;

/// <summary>One of the game's .iwd files, which are ordinary zip files with pictures and sounds.</summary>
public sealed class GameArchive
{
	const uint EndMark = 0x06054B50, EntryMark = 0x02014B50, FileMark = 0x04034B50;
	const int EndSize = 22, EntrySize = 46, FileSize = 30, LongestComment = 65535;

	readonly record struct Entry( uint At, int Packed, int Size, int Method );

	readonly Func<Stream> _open;
	readonly Dictionary<string, Entry> _entries = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The paths of everything in it.</summary>
	public IEnumerable<string> Files => _entries.Keys;

	public GameArchive( Func<Stream> open )
	{
		_open = open;
		using var file = open();
		int tail = (int)Math.Min( file.Length, EndSize + LongestComment );
		file.Position = file.Length - tail;
		var end = new byte[tail];
		file.ReadExactly( end );
		int at = tail - EndSize;
		while ( at >= 0 && BitConverter.ToUInt32( end, at ) != EndMark ) at--;
		if ( at < 0 ) throw new InvalidDataException( "Not a zip file" );

		int count = BitConverter.ToUInt16( end, at + 10 );
		var list = new byte[BitConverter.ToUInt32( end, at + 12 )];
		file.Position = BitConverter.ToUInt32( end, at + 16 );
		file.ReadExactly( list );
		for ( int i = 0, p = 0; i < count && p + EntrySize <= list.Length && BitConverter.ToUInt32( list, p ) == EntryMark; i++ )
		{
			int name = BitConverter.ToUInt16( list, p + 28 );
			_entries[Encoding.Latin1.GetString( list, p + EntrySize, name )] = new( BitConverter.ToUInt32( list, p + 42 ), BitConverter.ToInt32( list, p + 20 ), BitConverter.ToInt32( list, p + 24 ), BitConverter.ToUInt16( list, p + 10 ) );
			p += EntrySize + name + BitConverter.ToUInt16( list, p + 30 ) + BitConverter.ToUInt16( list, p + 32 );
		}
	}

	/// <summary>The first bytes of a file, or null when it isn't in this one or they can't be had without the rest.</summary>
	public byte[] ReadStart( string path, int most ) => _entries.TryGetValue( path, out var entry ) && entry.Method == 0 ? Read( path, most ) : null;

	/// <summary>A file by its path, or null when it isn't in this one.</summary>
	public byte[] Read( string path, int most = int.MaxValue )
	{
		if ( !_entries.TryGetValue( path, out var entry ) ) return null;
		using var file = _open();
		file.Position = entry.At;
		var head = new byte[FileSize];
		file.ReadExactly( head );
		if ( BitConverter.ToUInt32( head ) != FileMark ) throw new InvalidDataException( $"{path} isn't where the zip file says" );
		file.Position = entry.At + FileSize + BitConverter.ToUInt16( head, 26 ) + BitConverter.ToUInt16( head, 28 );
		var packed = new byte[Math.Min( entry.Packed, most )];
		file.ReadExactly( packed );
		if ( entry.Method == 0 ) return packed;

		var data = new byte[entry.Size];
		using var unpack = new DeflateStream( new MemoryStream( packed ), CompressionMode.Decompress );
		unpack.ReadExactly( data );
		return data;
	}
}
