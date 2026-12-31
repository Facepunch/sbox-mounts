using System;
using System.Buffers.Binary;

namespace FromSoftware;

/// <summary>
/// A Havok 2015 tagfile. Every object is an item with a named type, and pointers are item indices.
/// Field offsets are fixed, as every file in the game was written by the same SDK version.
/// </summary>
sealed class HavokFile : IDisposable
{
	public readonly record struct Item( string Type, long Offset, int Count );

	const string SupportedVersion = "20150100";

	readonly ArchiveData _data;
	readonly Dictionary<string, (long Start, long End)> _sections = [];
	readonly long _objects;

	public Item[] Items { get; }

	public HavokFile( byte[] bytes )
	{
		_data = ArchiveData.Open( new MemoryStream( bytes ) );
		ReadSections( 0, _data.Length, 0 );

		var (version, versionEnd) = Section( "SDKV" );
		if ( versionEnd - version != 8 || System.Text.Encoding.ASCII.GetString( _data.Slice( version, 8 ) ) != SupportedVersion )
			throw new InvalidDataException( "Unsupported Havok version" );

		_objects = Section( "DATA" ).Start;
		var types = ReadTypeNames();
		var (items, itemsEnd) = Section( "ITEM" );
		Items = new Item[(itemsEnd - items) / 12];
		for ( var i = 0; i < Items.Length; i++ )
		{
			var entry = items + i * 12L;
			var type = (int)(_data.UInt32( entry ) & 0xFFFFFF);
			Items[i] = new Item( type < types.Length ? types[type] : null, _data.UInt32( entry + 4 ), _data.Int32( entry + 8 ) );
		}
	}

	(long Start, long End) Section( string name ) => _sections.TryGetValue( name, out var section )
		? section
		: throw new InvalidDataException( $"Havok file has no {name} section" );

	void ReadSections( long start, long end, int depth )
	{
		if ( depth > 4 ) throw new InvalidDataException( "Havok sections nest too deeply" );
		while ( start < end )
		{
			var header = BinaryPrimitives.ReadUInt32BigEndian( _data.Slice( start, 4 ) );
			long size = header & 0x3FFFFFFF;
			if ( size < 8 || start + size > end ) throw new InvalidDataException( "Invalid Havok section" );

			_sections[System.Text.Encoding.ASCII.GetString( _data.Slice( start + 4, 4 ) )] = (start + 8, start + size);
			if ( header >> 30 == 0 ) ReadSections( start + 8, start + size, depth + 1 );
			start += size;
		}
	}

	string[] ReadTypeNames()
	{
		var (strings, stringsEnd) = Section( "TSTR" );
		var names = System.Text.Encoding.ASCII.GetString( _data.Slice( strings, stringsEnd - strings ) ).Split( '\0' );

		var (at, end) = Section( "TNAM" );
		var count = Packed( ref at, end );
		if ( count > end - at + 1 ) throw new InvalidDataException( $"Invalid number of Havok types {count}" );
		var types = new string[count];
		for ( var i = 1; i < types.Length; i++ )
		{
			var name = Packed( ref at, end );
			types[i] = name < names.Length ? names[name] : throw new InvalidDataException( "Invalid Havok type name" );
			for ( var parameters = Packed( ref at, end ); parameters > 0; parameters-- )
			{
				Packed( ref at, end );
				Packed( ref at, end );
			}
		}

		return types;
	}

	/// <summary>Reads an integer whose leading bits say how many bytes it takes.</summary>
	int Packed( ref long at, long end )
	{
		int first = _data.Byte( at );
		var (length, value) = first switch
		{
			< 0x80 => (1, first),
			< 0xC0 => (2, first & 0x3F),
			< 0xE0 => (3, first & 0x1F),
			< 0xF0 => (4, first & 0x0F),
			_ => throw new InvalidDataException( "Unsupported Havok integer" )
		};
		if ( at + length > end ) throw new InvalidDataException( "Truncated Havok integer" );
		for ( var i = 1; i < length; i++ ) value = value << 8 | _data.Byte( at + i );
		at += length;
		return value;
	}

	public IEnumerable<Item> OfType( string type ) => Items.Where( x => x.Type == type );
	public Item Single( string type ) => OfType( type ).FirstOrDefault() is { Type: not null } item ? item : throw new InvalidDataException( $"Havok file has no {type}" );

	/// <summary>Follows a pointer or array field.</summary>
	public Item Follow( long offset )
	{
		var index = _data.UInt32( _objects + offset );
		return index < Items.Length ? Items[index] : throw new InvalidDataException( "Invalid Havok pointer" );
	}

	public ReadOnlySpan<byte> Bytes( long offset, long count ) => _data.Slice( _objects + offset, count );
	public int Int32( long offset ) => _data.Int32( _objects + offset );
	public short Int16( long offset ) => _data.Int16( _objects + offset );
	public ushort UInt16( long offset ) => _data.UInt16( _objects + offset );
	public float Float( long offset ) => _data.Single( _objects + offset );
	public System.Numerics.Vector3 Vector3( long offset ) => _data.Vector3( _objects + offset );

	public string Text( long offset )
	{
		var item = Follow( offset );
		return item.Count > 0 ? System.Text.Encoding.ASCII.GetString( Bytes( item.Offset, item.Count - 1 ) ) : "";
	}

	public void Dispose() => _data.Dispose();
}
