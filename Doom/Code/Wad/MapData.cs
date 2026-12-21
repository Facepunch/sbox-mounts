using System;
using System.Buffers.Binary;
using System.Text;

namespace Doom.Wad;

public enum MapFormat
{
	/// <summary>Vanilla Doom binary format.</summary>
	Doom,

	/// <summary>Hexen binary format (has a BEHAVIOR lump). Different THINGS and LINEDEFS records.</summary>
	Hexen,

	/// <summary>Text based UDMF (TEXTMAP).</summary>
	Udmf,
}

/// <summary>
/// One level: a marker lump (E1M1, MAP01) and the data lumps that follow it.
/// Binary records are parsed on first access and cached.
/// </summary>
public sealed partial class MapData
{
	private delegate T Parser<T>( ReadOnlySpan<byte> record );

	private readonly Lazy<Bsp> bsp;
	private readonly Lazy<TextMap> textMap;

	internal MapData( Lump marker, IReadOnlyDictionary<string, Lump> lumps )
	{
		Marker = marker;
		bsp = new( ReadBsp );
		Lumps = lumps;
		if ( lumps.TryGetValue( "TEXTMAP", out var text ) )
		{
			Format = MapFormat.Udmf;
			textMap = new( () => TextMap.Read( text ) );
		}
		else Format = lumps.ContainsKey( "BEHAVIOR" ) ? MapFormat.Hexen : MapFormat.Doom;
	}

	public string Name => Marker.Name;

	public Lump Marker { get; }

	public WadFile Wad => Marker.Wad;

	public MapFormat Format { get; }

	/// <summary>The raw data lumps of this map by name (THINGS, LINEDEFS, SIDEDEFS, NODES ...).</summary>
	public IReadOnlyDictionary<string, Lump> Lumps { get; }

	public IReadOnlyList<Thing> Things => field ??= Format switch
	{
		MapFormat.Udmf => textMap.Value.Things,
		MapFormat.Hexen => Read( "THINGS", 20, ParseHexenThing ),
		_ => Read( "THINGS", 10, ParseThing )
	};
	public IReadOnlyList<Linedef> Linedefs => field ??= Format switch
	{
		MapFormat.Udmf => textMap.Value.Linedefs,
		MapFormat.Hexen => Read( "LINEDEFS", 16, ParseHexenLine ),
		_ => Read( "LINEDEFS", 14, ParseLinedef )
	};
	public IReadOnlyList<Vertex> Vertexes => bsp.Value.Vertices;
	public IReadOnlyList<Sidedef> Sidedefs => field ??= (IReadOnlyList<Sidedef>)textMap?.Value.Sidedefs ?? Read( "SIDEDEFS", 30, ParseSidedef );
	public IReadOnlyList<Sector> Sectors => field ??= (IReadOnlyList<Sector>)textMap?.Value.Sectors ?? Read<Sector>( "SECTORS", 26, Format == MapFormat.Hexen ? ParseHexenSector : ParseSector );
	public IReadOnlyList<Seg> Segs => bsp.Value.Segs;
	public IReadOnlyList<Subsector> Subsectors => bsp.Value.Subsectors;
	public IReadOnlyList<Node> Nodes => bsp.Value.Nodes;

	public override string ToString() => Name;

	private T[] Read<T>( string lumpName, int recordSize, Parser<T> parse, bool optional = false )
	{
		if ( !Lumps.TryGetValue( lumpName, out var lump ) )
		{
			if ( optional ) return [];
			throw new InvalidDataException( $"{Name} has no {lumpName} lump." );
		}

		// Trailing partial records are ignored, as vanilla does.
		return Records( lump.ReadAllBytes(), recordSize, parse );
	}

	private static T[] Records<T>( ReadOnlySpan<byte> data, int recordSize, Parser<T> parse )
	{
		var result = new T[data.Length / recordSize];
		for ( int i = 0; i < result.Length; i++ )
			result[i] = parse( data.Slice( i * recordSize, recordSize ) );
		return result;
	}

	/// <summary>Texture and flat names are 8 ASCII bytes, null padded.</summary>
	internal static string ParseName( ReadOnlySpan<byte> raw )
	{
		int len = raw.IndexOf( (byte)0 );
		if ( len < 0 ) len = raw.Length;
		return Encoding.ASCII.GetString( raw[..len] ).Trim().ToUpperInvariant();
	}

	private static short I16( ReadOnlySpan<byte> r, int at ) => BinaryPrimitives.ReadInt16LittleEndian( r[at..] );
	private static ushort U16( ReadOnlySpan<byte> r, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( r[at..] );

	private static Vertex ParseVertex( ReadOnlySpan<byte> r ) => new( I16( r, 0 ), I16( r, 2 ) );

	private static Linedef ParseLinedef( ReadOnlySpan<byte> r ) => new(
		U16( r, 0 ), U16( r, 2 ), (LinedefFlags)U16( r, 4 ), U16( r, 6 ), U16( r, 8 ), U16( r, 10 ), U16( r, 12 ) ) { Id = U16( r, 8 ) };

	private static Thing ParseThing( ReadOnlySpan<byte> r ) => new(
		I16( r, 0 ), I16( r, 2 ), I16( r, 4 ), U16( r, 6 ), (ThingFlags)U16( r, 8 ) );

	// x, y, upper[8], lower[8], middle[8], sector
	private static Sidedef ParseSidedef( ReadOnlySpan<byte> r ) => new(
		I16( r, 0 ), I16( r, 2 ), ParseName( r.Slice( 4, 8 ) ), ParseName( r.Slice( 12, 8 ) ), ParseName( r.Slice( 20, 8 ) ), U16( r, 28 ) );

	// floor, ceiling, floor flat[8], ceiling flat[8], light, special, tag
	private static Sector ParseSector( ReadOnlySpan<byte> r ) => new(
		I16( r, 0 ), I16( r, 2 ), ParseName( r.Slice( 4, 8 ) ), ParseName( r.Slice( 12, 8 ) ), I16( r, 20 ), U16( r, 22 ), U16( r, 24 ) )
		{ IsSecret = SectorSpecials.IsSecret( U16( r, 22 ) ) };

	// start, end, angle, linedef, direction (0 = same as linedef), offset
	private static Seg ParseSeg( ReadOnlySpan<byte> r ) => new(
		U16( r, 0 ), U16( r, 2 ), U16( r, 6 ), I16( r, 8 ) != 0 );

	private static Subsector ParseSubsector( ReadOnlySpan<byte> r ) => new( U16( r, 0 ), U16( r, 2 ) );

	// x, y, dx, dy, right bbox[4], left bbox[4], right child, left child. The bounding boxes are skipped.
	private static Node ParseNode( ReadOnlySpan<byte> r, int right, int left ) => new( I16( r, 0 ), I16( r, 2 ), I16( r, 4 ), I16( r, 6 ), right, left );
}
