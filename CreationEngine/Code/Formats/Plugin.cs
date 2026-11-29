using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CreationEngine.Formats;

/// <summary>
/// The header of a record or group in a <see cref="Plugin"/>.
/// </summary>
/// <param name="Type">What a record is, or <see cref="Plugin.Group"/>.</param>
/// <param name="FormId">A record's global form ID, or that of the form a group holds the children of.</param>
/// <param name="Label">A top level group's record type.</param>
/// <param name="GroupType">What kind of group this is.</param>
/// <param name="Flags">A record's flags.</param>
/// <param name="Start">Where the contents start in the plugin.</param>
/// <param name="End">Where the contents end in the plugin.</param>
public readonly record struct PluginEntry( string Type, uint FormId, string Label, PluginGroup GroupType, RecordFlags Flags, long Start, long End )
{
	public bool IsGroup => Type == Plugin.Group;
}

public enum PluginGroup
{
	Top = 0,
	WorldChildren = 1,
	InteriorBlock = 2,
	InteriorSubBlock = 3,
	ExteriorBlock = 4,
	ExteriorSubBlock = 5,
	CellChildren = 6,
	PersistentChildren = 8,
	TemporaryChildren = 9,
}

[Flags]
public enum RecordFlags : uint
{
	Deleted = 1u << 5,
	/// <summary>On a plugin's header, that its text is kept elsewhere.</summary>
	Localized = 1u << 7,
	InitiallyDisabled = 1u << 11,
	Compressed = 1u << 18,
	/// <summary>On a static, that it's only for the editor.</summary>
	Marker = 1u << 23,
}

/// <summary>
/// An ESM plugin, as written for Skyrim Special Edition.
/// </summary>
public sealed class Plugin : IDisposable
{
	public const string Group = "GRUP";

	const int HeaderSize = 24;

	/// <summary>The load index of forms that belong to a plugin that isn't loaded.</summary>
	const uint MissingMaster = 0xFF;

	readonly Stream stream;

	// The load index of the plugin that each index in this plugin's form IDs refers to.
	readonly uint[] owners;

	readonly PluginEntry header;

	/// <summary>The plugin's file name.</summary>
	public string Name { get; }

	/// <summary>Whether its text is kept in a <see cref="StringTable"/>.</summary>
	public bool IsLocalized => (header.Flags & RecordFlags.Localized) != 0;

	/// <param name="name">The plugin's file name.</param>
	/// <param name="stream">The plugin file.</param>
	/// <param name="index">This plugin's place in the load order.</param>
	/// <param name="loadOrder">The place in the load order of each plugin before it.</param>
	public Plugin( string name, Stream stream, int index, IReadOnlyDictionary<string, int> loadOrder )
	{
		this.stream = stream;
		Name = name;

		owners = [(uint)index];
		header = ReadEntry( 0, stream.Length );
		if ( header.Type != "TES4" )
			throw new InvalidDataException( "Not a plugin." );

		var masters = ReadFields( header )
			.Where( x => x.Type == "MAST" )
			.Select( x => loadOrder.TryGetValue( x.String(), out int master ) ? (uint)master : MissingMaster );
		owners = [.. masters, (uint)index];
	}

	/// <summary>The global form ID for one stored in this plugin.</summary>
	uint Resolve( uint formId ) => owners[Math.Min( formId >> 24, owners.Length - 1 )] << 24 | formId & 0xFFFFFF;

	/// <summary>The global form ID that a field stores.</summary>
	public uint FormId( PluginField field ) => Resolve( field.UInt32() );

	public IEnumerable<PluginEntry> TopLevel() => Entries( header.End, stream.Length );
	public IEnumerable<PluginEntry> Children( PluginEntry group ) => Entries( group.Start, group.End );

	/// <summary>Every record in a group, including those in the groups inside it.</summary>
	public IEnumerable<PluginEntry> Records( PluginEntry group )
	{
		foreach ( var entry in Children( group ) )
		{
			if ( !entry.IsGroup )
			{
				yield return entry;
				continue;
			}

			foreach ( var record in Records( entry ) )
				yield return record;
		}
	}

	IEnumerable<PluginEntry> Entries( long start, long end )
	{
		while ( start < end )
		{
			var entry = ReadEntry( start, end );
			yield return entry;
			start = entry.End;
		}
	}

	PluginEntry ReadEntry( long position, long limit )
	{
		Span<byte> data = stackalloc byte[HeaderSize];
		Read( position, data );

		var type = Encoding.Latin1.GetString( data[..4] );
		uint size = BinaryPrimitives.ReadUInt32LittleEndian( data[4..] );
		uint third = BinaryPrimitives.ReadUInt32LittleEndian( data[8..] );
		uint fourth = BinaryPrimitives.ReadUInt32LittleEndian( data[12..] );

		// A group's size includes its header.
		bool isGroup = type == Group;
		long start = position + HeaderSize;
		long end = isGroup ? position + size : start + size;
		if ( end < start || end > limit )
			throw new InvalidDataException( $"Plugin entry {type} is outside its parent." );

		if ( !isGroup )
			return new( type, Resolve( fourth ), null, default, (RecordFlags)third, start, end );

		var group = (PluginGroup)fourth;
		return group == PluginGroup.Top
			? new( type, 0, Encoding.Latin1.GetString( data[8..12] ), group, default, start, end )
			: new( type, Resolve( third ), null, group, default, start, end );
	}

	public List<PluginField> ReadFields( PluginEntry record )
	{
		var data = new byte[record.End - record.Start];
		Read( record.Start, data );

		if ( (record.Flags & RecordFlags.Compressed) != 0 )
		{
			int size = BinaryPrimitives.ReadInt32LittleEndian( data );
			const int start = 6; // past the size and the zlib header
			using var deflate = new DeflateStream( new MemoryStream( data, start, data.Length - start ), CompressionMode.Decompress );
			data = new byte[size];
			deflate.ReadExactly( data );
		}

		var fields = new List<PluginField>();
		int position = 0;
		int? largeSize = null;
		while ( position < data.Length )
		{
			var type = Encoding.Latin1.GetString( data, position, 4 );
			int size = largeSize ?? BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( position + 4 ) );
			position += 6;
			if ( size < 0 || size > data.Length - position )
				throw new InvalidDataException( $"Plugin field {type} is outside its record." );

			// Comes before a field whose size doesn't fit in 16 bits.
			largeSize = type == "XXXX" ? BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( position ) ) : null;
			if ( largeSize is null )
				fields.Add( new PluginField( type, data.AsMemory( position, size ) ) );
			position += size;
		}
		return fields;
	}

	void Read( long position, Span<byte> buffer )
	{
		lock ( stream )
		{
			stream.Position = position;
			stream.ReadExactly( buffer );
		}
	}

	public void Dispose() => stream.Dispose();
}

/// <summary>
/// One field of a plugin's record.
/// </summary>
public readonly record struct PluginField( string Type, ReadOnlyMemory<byte> Data )
{
	public byte Byte( int offset = 0 ) => Data.Span[offset];
	public int Int32( int offset = 0 ) => BinaryPrimitives.ReadInt32LittleEndian( Data.Span[offset..] );
	public ushort UInt16( int offset = 0 ) => BinaryPrimitives.ReadUInt16LittleEndian( Data.Span[offset..] );
	public uint UInt32( int offset = 0 ) => BinaryPrimitives.ReadUInt32LittleEndian( Data.Span[offset..] );
	public float Single( int offset = 0 ) => BinaryPrimitives.ReadSingleLittleEndian( Data.Span[offset..] );
	public Vector3 Vector3( int offset = 0 ) => new( Single( offset ), Single( offset + 4 ), Single( offset + 8 ) );
	public Color32 Color( int offset = 0 ) => new( Data.Span[offset], Data.Span[offset + 1], Data.Span[offset + 2] );
	public string String() => Encoding.Latin1.GetString( Data.Span ).TrimEnd( '\0' );
}
