using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>A texture table entry: size, PVR format word, and where it starts in its texDC file.</summary>
readonly record struct TextureInfo( int Width, int Height, uint Format, int Offset );

/// <summary>
/// The tables the game keeps in Crazy Taxi.exe's .data rather than in its data files, read at their addresses in the
/// Steam build (found in its code):
/// <list type="bullet">
/// <item>The texture tables: 16-byte entries (s16 width, s16 height, u32 PVR format, u32 address, u32 0) ending at an
/// address of -1. The common one (texDC0) is used with base 1500, a stage's (texDC1-3) with base 2000; addresses are
/// the Dreamcast's, the file being loaded at 0x0CB40000. Stage tables are chosen in FUN_005049f0.</item>
/// <item>The placed objects' models: 28 pointers (by object type), each to a list of model addresses (by variant), in
/// the Dreamcast's memory: polDC0 loads at 0x0C390000, a stage's polDC at 0x0C5E0000.</item>
/// </list>
/// </summary>
sealed class GameExe
{
	public const uint TextureFileBase = 0x0CB40000;
	public const uint CommonPolBase = 0x0C390000;
	public const uint StagePolBase = 0x0C5E0000;

	const uint CommonTextureTable = 0x01361BA0;
	static readonly uint[] StageTextureTables = { 0x01364620, 0x01365B30, 0x01366F80 };
	const uint ObjectModelRoots = 0x01352530;
	public const int ObjectTypeCount = 28;

	readonly byte[] _data;
	readonly List<(uint Va, int Size, int Raw)> _sections = new();

	public readonly List<TextureInfo> CommonTextures;
	public readonly List<TextureInfo>[] StageTextures = new List<TextureInfo>[3];

	public GameExe( byte[] data )
	{
		_data = data;
		int pe = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 0x3c ) );
		if ( pe <= 0 || pe + 24 > data.Length || data[pe] != 'P' || data[pe + 1] != 'E' ) throw new InvalidDataException( "Crazy Taxi.exe is not a PE file" );
		int count = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( pe + 6 ) );
		int optional = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( pe + 20 ) );
		uint imageBase = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( pe + 24 + 28 ) );
		int s = pe + 24 + optional;
		for ( int i = 0; i < count; i++, s += 40 )
		{
			uint va = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( s + 12 ) );
			int rawSize = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( s + 16 ) );
			int raw = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( s + 20 ) );
			_sections.Add( (imageBase + va, rawSize, raw) );
		}

		CommonTextures = ReadTextureTable( CommonTextureTable );
		for ( int i = 0; i < 3; i++ ) StageTextures[i] = ReadTextureTable( StageTextureTables[i] );
	}

	int Offset( uint va, int length )
	{
		foreach ( var (start, size, raw) in _sections )
			if ( va >= start && va + (uint)length <= start + (uint)size ) return raw + (int)(va - start);
		throw new InvalidDataException( $"Address 0x{va:X8} is not in Crazy Taxi.exe's file (not the Steam build?)" );
	}

	public byte ReadU8( uint va ) => _data[Offset( va, 1 )];
	public uint ReadU32( uint va ) => BinaryPrimitives.ReadUInt32LittleEndian( _data.AsSpan( Offset( va, 4 ) ) );

	List<TextureInfo> ReadTextureTable( uint va )
	{
		var list = new List<TextureInfo>();
		for ( int i = 0; i < 4096; i++ )
		{
			int o = Offset( va + (uint)(16 * i), 16 );
			uint address = BinaryPrimitives.ReadUInt32LittleEndian( _data.AsSpan( o + 8 ) );
			if ( address == 0xFFFFFFFF ) break;
			short w = BinaryPrimitives.ReadInt16LittleEndian( _data.AsSpan( o ) );
			short h = BinaryPrimitives.ReadInt16LittleEndian( _data.AsSpan( o + 2 ) );
			uint format = BinaryPrimitives.ReadUInt32LittleEndian( _data.AsSpan( o + 4 ) );
			list.Add( new TextureInfo( w, h, format, address == 0 ? -1 : (int)(address - TextureFileBase) ) );
		}
		if ( list.Count == 0 || list[0].Offset != 0 )
			throw new InvalidDataException( $"No texture table at 0x{va:X8} (not the Steam build of Crazy Taxi.exe?)" );
		return list;
	}

	const uint ObjectBehaviours = 0x01351F40;

	/// <summary>Arcade and Original's 2D collision grid (FUN_0050E6F0): its cell table in the collision image, and its cell count.</summary>
	public (uint Table, int Cells) Collision2D( int stage ) => stage == 1
		? (0x0CDF6150u, (int)ReadU32( 0x0059B040 + 24 ))
		: (0x0CE36B90u, (int)ReadU32( 0x0059B328 + 24 ));

	// --- Crazy Box ---------------------------------------------------------------------------------------------------

	/// <summary>
	/// Crazy Box's challenges with a course of their own, in slot order, named as the exe's list at 0x005872BC does.
	/// The sixteenth, S-S Crazy Attack, is played in the Arcade city (FUN_00518F30).
	/// </summary>
	public static readonly string[] Challenges =
	{
		"1-1 Crazy Jump", "1-2 Crazy Flag", "1-3 Crazy Balloons", "1-S Crazy Bowling",
		"2-1 Crazy Drift", "2-2 Crazy Turn", "2-3 Crazy Bound", "2-S Crazy Zigzag",
		"3-1 Crazy Rush", "3-2 Crazy Jam", "3-3 Crazy Pole", "3-S Crazy Zigzag 2",
		"S-1 Crazy Through", "S-2 Crazy Parking", "S-3 Crazy Party",
	};

	/// <summary>
	/// The world pieces a challenge shows: a run of the exe's list of Binc3 entries (0x00595720), by the challenge's start
	/// (0x0056C2F8) and count (0x013AF830).
	/// </summary>
	public List<int> ChallengePieces( int slot )
	{
		int start = (int)ReadU32( 0x0056C2F8 + (uint)(4 * slot) ), count = (int)ReadU32( 0x013AF830 + (uint)(4 * slot) );
		return Enumerable.Range( start, count ).Select( i => (int)ReadU32( 0x00595720 + (uint)(4 * i) ) ).ToList();
	}

	/// <summary>
	/// A challenge's collision grids: cell tables by slot (0x013E5C1C the 3D, 0x013E6D44 the 2D), each with the index of its
	/// eight-dword parameter block (0x013E6694, 0x013E8F70; blocks at 0x0059B5D0, the cell count their seventh dword).
	/// </summary>
	public ((uint Table, int Cells) Floor, (uint Table, int Cells) Walls) ChallengeCollision( int slot )
	{
		(uint, int) Grid( uint tables, uint blocks ) => (ReadU32( tables + (uint)(4 * slot) ),
			(int)ReadU32( 0x0059B5D0 + 32 * ReadU32( blocks + (uint)(4 * slot) ) + 24 ));
		return (Grid( 0x013E5C1C, 0x013E6694 ), Grid( 0x013E6D44, 0x013E8F70 ));
	}

	/// <summary>The groups of objDC3 a challenge brings out, as [first, end) (FUN_00525450's own cases).</summary>
	public static (int First, int End) ChallengeObjects( int slot ) => slot switch
	{
		3 => (0, 1),
		1 => (1, 3),
		8 => (3, 4),
		9 => (4, 10),
		14 => (10, 24),
		_ => (0, 0),
	};

	/// <summary>Where the taxi starts a challenge, and its heading (16-bit turn): 0x0056C8C0, 16 bytes each (FUN_004DFD60).</summary>
	public (Vector3 Position, int Heading) ChallengeStart( int slot )
	{
		uint at = 0x0056C8C0 + (uint)(16 * slot);
		return (ReadVector( at ), (int)(ReadU32( at + 12 ) & 0xFFFF));
	}

	// --- What moves --------------------------------------------------------------------------------------------------

	/// <summary>
	/// The shadows of a stage's places (under its bridges, in its tunnels): closed volumes in its polDC, already in place,
	/// that shade what's inside them (FUN_004E5550): the exe's list at 0x013A3C90, its first ten the Arcade's and the next
	/// nine the Original's (FUN_004E5470).
	/// </summary>
	public List<uint> ShadowVolumes( int stage ) => stage switch
	{
		1 => Addresses( 0x013A3C90, 10 ),
		2 => Addresses( 0x013A3CB8, 9 ),
		_ => new(),
	};

	/// <summary>
	/// The stage's water, as lists of thirty models already in place, shown in turn, one every two sixtieths of a second
	/// (FUN_004E5F10): the Arcade's fountain; the Original's, and its river. The Original draws its fountain twice, the
	/// second 300 units along x.
	/// </summary>
	public List<(List<uint> Frames, Vector3 Offset)> Flipbooks( int stage ) => stage switch
	{
		1 => new() { (Addresses( 0x013A3A10, 30 ), Vector3.Zero) },
		2 => new()
		{
			(Addresses( 0x013A3A88, 30 ), Vector3.Zero),
			(Addresses( 0x013A3A88, 30 ), new Vector3( ReadF32( 0x0059F9FC ), 0, 0 )),
			(Addresses( 0x013A3B00, 30 ), Vector3.Zero),
		},
		_ => new(),
	};

	/// <summary>How high deep water stands (FUN_00509D50): the Arcade's sea, the Original's river, and Crazy Box's second.</summary>
	public float WaterLevel( int stage, int challenge ) => (stage, challenge) switch
	{
		(1, _ ) => ReadF32( 0x005A0114 ),
		(2, _ ) => ReadF32( 0x0059FD94 ),
		(3, 1 ) => ReadF32( 0x005A0110 ),
		_ => 0,
	};

	List<uint> Addresses( uint va, int count ) => Enumerable.Range( 0, count ).Select( i => ReadU32( va + (uint)(4 * i) ) ).ToList();

	/// <summary>A vehicle's body and shadow models: dwords 0 and 2 of its 0xA8-byte record at 0x0059C500.</summary>
	public (uint Body, uint Shadow) Vehicle( int type ) => (ReadU32( 0x0059C500 + (uint)(0xA8 * type) ), ReadU32( 0x0059C500 + (uint)(0xA8 * type) + 8 ));

	/// <summary>
	/// A route of the stage's splDC (loaded at 0x0C328000): its points, and its cruising speed in units a sixtieth of a second.
	/// Its 12-byte descriptor (0x013E6D80 Arcade, 0x013E7B18 Original) points at the points, their count, and a header
	/// whose low four bits pick the speed (0x00597434: 18, 25, 40, 90, 100... km/h at a tenth of a metre a unit).
	/// </summary>
	public (List<Vector3> Points, float Speed) Route( int stage, int index, ReadOnlySpan<byte> spl )
	{
		const uint Base = 0x0C328000;
		uint at = (stage == 1 ? 0x013E6D80u : 0x013E7B18u) + (uint)(12 * index);
		int points = (int)(ReadU32( at ) - Base), count = BinaryPrimitives.ReadInt32LittleEndian( spl[(int)(ReadU32( at + 4 ) - Base)..] );
		var list = new List<Vector3>( count );
		for ( int i = 0; i < count; i++ )
		{
			var p = spl[(points + 12 * i)..];
			list.Add( new Vector3( BinaryPrimitives.ReadSingleLittleEndian( p ), BinaryPrimitives.ReadSingleLittleEndian( p[4..] ), BinaryPrimitives.ReadSingleLittleEndian( p[8..] ) ) );
		}
		return (list, ReadF32( 0x00597434 + 4 * (ReadU32( ReadU32( at + 8 ) ) & 0xF) ));
	}

	/// <summary>
	/// An Original railway route's stations (FUN_00507310): 12-byte records from 0x013E6878 for routes 315-318, pointing at
	/// pairs of route points; a train slows between them and stops two points before the second.
	/// </summary>
	public List<(int First, int Last)> Stations( int route )
	{
		uint record = 0x013E6878 + (uint)(12 * (route - 315)), pairs = ReadU32( record + 4 );
		int count = (int)ReadU32( record + 8 );
		return Enumerable.Range( 0, count ).Select( i => ((int)ReadU32( pairs + (uint)(8 * i) ), (int)ReadU32( pairs + (uint)(8 * i) + 4 )) ).ToList();
	}

	/// <summary>
	/// The part of the Arcade the helicopter guards, as four ground corners (x, z): region 8 of the 32-byte quads at
	/// 0x0059A0A0 (FUN_0050B140 calls it out while the player is there); and its home (FUN_0050A9B0).
	/// </summary>
	public (Vector2[] Region, Vector3 Home) Helicopter()
	{
		const uint Quad = 0x0059A0A0 + 8 * 32;
		var region = Enumerable.Range( 0, 4 ).Select( i => new Vector2( ReadF32( Quad + (uint)(8 * i) ), ReadF32( Quad + (uint)(8 * i) + 4 ) ) ).ToArray();
		return (region, new Vector3( ReadF32( 0x005A0D84 ), ReadF32( 0x005A0D80 ), ReadF32( 0x005A0D7C ) ));
	}

	public float ReadF32( uint va ) => BinaryPrimitives.ReadSingleLittleEndian( _data.AsSpan( Offset( va, 4 ) ) );
	public Vector3 ReadVector( uint va ) => new( ReadF32( va ), ReadF32( va + 4 ), ReadF32( va + 8 ) );

	/// <summary>
	/// An object type's tilt about the game's X axis (16-bit turn): word +0x0C of its nine-dword behaviour row, which
	/// FUN_00525280 hands to D3DXMatrixRotationX before the heading. Only type 5 has one (a quarter turn).
	/// </summary>
	public int ObjectTilt( int type ) => type < 0 || type >= ObjectTypeCount ? 0 : (int)(ReadU32( ObjectBehaviours + (uint)(36 * type) + 12 ) & 0xFFFF);

	/// <summary>An object type's mass: float +0x18 of its behaviour row.</summary>
	public float ObjectMass( int type ) => type < 0 || type >= ObjectTypeCount ? 60 : ReadF32( ObjectBehaviours + (uint)(36 * type) + 24 );

	/// <summary>The number of the sound an object type makes when it's hit (FUN_005256F0), as SoundData/sedata_adx.dat lists them.</summary>
	public uint ObjectSound( int type ) => type < 0 || type >= ObjectTypeCount ? 0 : ReadU32( ObjectBehaviours + (uint)(36 * type) + 20 );

	/// <summary>The model address for an object type and variant, or 0 when the table has none there.</summary>
	public uint ObjectModel( int type, int variant )
	{
		if ( type < 0 || type >= ObjectTypeCount || variant < 0 || variant > 255 ) return 0;
		uint list = ReadU32( ObjectModelRoots + (uint)(4 * type) );
		uint model = ReadU32( list + (uint)(4 * variant) );
		return model >= CommonPolBase && model < 0x0C700000 ? model : 0;
	}
}
