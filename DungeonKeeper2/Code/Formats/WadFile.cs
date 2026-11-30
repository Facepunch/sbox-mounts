using System.Buffers.Binary;

namespace DungeonKeeper2;

/// <summary>
/// A Bullfrog "DWFB" archive. Entries are stored whole or RefPack compressed and are read on demand.
/// </summary>
sealed class WadFile : IDisposable
{
	public readonly record struct Entry( string Name, int Offset, int StoredSize, bool Compressed );

	const int HeaderSize = 0x58;
	const int EntrySize = 40;
	const int CompressedType = 4;

	readonly Stream _stream;
	readonly Dictionary<string, Entry> _entries = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyCollection<Entry> Entries => _entries.Values;

	public WadFile( Stream stream )
	{
		_stream = stream;

		var header = Read( 0, HeaderSize );
		if ( header[0] != 'D' || header[1] != 'W' || header[2] != 'F' || header[3] != 'B' )
			throw new InvalidDataException( "Not a DWFB archive" );

		int count = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 0x48 ) );
		int namesOffset = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 0x4C ) );
		int namesSize = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 0x50 ) );

		var table = Read( HeaderSize, checked(count * EntrySize) );
		var names = Read( namesOffset, namesSize );

		// A name that carries a folder sets it for the plain names that follow
		var folder = "";

		for ( int i = 0; i < count; i++ )
		{
			var row = table.AsSpan( i * EntrySize, EntrySize );
			int nameOffset = BinaryPrimitives.ReadInt32LittleEndian( row[4..] ) - namesOffset;
			int nameSize = BinaryPrimitives.ReadInt32LittleEndian( row[8..] );
			int offset = BinaryPrimitives.ReadInt32LittleEndian( row[12..] );
			int storedSize = BinaryPrimitives.ReadInt32LittleEndian( row[16..] );
			int type = BinaryPrimitives.ReadInt32LittleEndian( row[20..] );

			var name = ByteReader.FixedString( names.AsSpan( nameOffset, nameSize ) ).Replace( '\\', '/' );
			int slash = name.LastIndexOf( '/' );
			if ( slash >= 0 )
				folder = name[..(slash + 1)];
			else
				name = folder + name;

			_entries[name] = new Entry( name, offset, storedSize, type == CompressedType );
		}
	}

	public bool Contains( string name ) => _entries.ContainsKey( name );

	/// <summary>The decompressed contents of an entry, or null when the archive has no such entry.</summary>
	public byte[] ReadEntry( string name )
	{
		if ( !_entries.TryGetValue( name, out var entry ) )
			return null;

		var stored = Read( entry.Offset, entry.StoredSize );
		return entry.Compressed ? RefPack.Decompress( stored ) : stored;
	}

	byte[] Read( int offset, int size )
	{
		var buffer = new byte[size];

		// Loaders run on any thread and share the one stream
		lock ( _stream )
		{
			_stream.Seek( offset, SeekOrigin.Begin );
			_stream.ReadExactly( buffer );
		}

		return buffer;
	}

	public void Dispose() => _stream.Dispose();
}
