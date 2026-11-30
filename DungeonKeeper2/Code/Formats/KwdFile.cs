using System.Buffers.Binary;

namespace DungeonKeeper2;

/// <summary>
/// The container of the game's data files, .kwd and .kld alike: one or more chunks, each an id, a
/// header that says how many items follow, and the items themselves.
/// </summary>
static class KwdFile
{
	public const int Map = 100;
	public const int Terrain = 110;
	public const int Rooms = 120;
	public const int Traps = 130;
	public const int Doors = 140;
	public const int Creatures = 170;
	public const int Things = 190;
	public const int Objects = 240;

	public readonly record struct Chunk( int Id, byte[] Header, byte[] Data )
	{
		/// <summary>The item count, or for a map its width.</summary>
		public int Count => BinaryPrimitives.ReadInt32LittleEndian( Header );

		/// <summary>A map's height.</summary>
		public int Height => BinaryPrimitives.ReadInt32LittleEndian( Header.AsSpan( 4 ) );
	}

	/// <summary>The first chunk of a file with this id.</summary>
	public static Chunk ReadChunk( byte[] file, int id )
	{
		var reader = new ByteReader( file );

		while ( !reader.AtEnd )
		{
			int chunkId = reader.ReadInt32();
			int sizeBytes = reader.ReadInt32();
			reader.Position += sizeBytes; // the chunk's size, we walk it instead
			reader.ReadInt32();

			var header = reader.ReadBytes( reader.ReadInt32() );
			reader.ReadInt32();
			var data = reader.ReadBytes( reader.ReadInt32() );

			if ( chunkId == id )
			{
				if ( header.Length < 8 )
					throw new InvalidDataException( $"Chunk {id} has a short header" );

				return new Chunk( chunkId, header, data );
			}
		}

		throw new InvalidDataException( $"File has no chunk {id}" );
	}

	/// <summary>Split a chunk of equally sized records, checking each is as large as its reader expects.</summary>
	public static IEnumerable<ArraySegment<byte>> ReadRecords( byte[] file, int id, int minimumSize )
	{
		var chunk = ReadChunk( file, id );
		int count = chunk.Count;
		if ( count <= 0 )
			yield break;

		int size = chunk.Data.Length / count;
		if ( size < minimumSize )
			throw new InvalidDataException( $"Chunk {id} has {size} byte records, expected at least {minimumSize}" );

		for ( int i = 0; i < count; i++ )
			yield return new ArraySegment<byte>( chunk.Data, i * size, size );
	}

	/// <summary>Numbers in these files are fixed point, with twelve fractional bits.</summary>
	public static float Fixed( ReadOnlySpan<byte> data ) => BinaryPrimitives.ReadInt32LittleEndian( data ) / 4096f;
}

enum ArtResourceType
{
	None = 0,
	Sprite = 1,
	Alpha = 2,
	AdditiveAlpha = 3,
	TerrainMesh = 4,
	Mesh = 5,
	AnimatingMesh = 6,
	ProceduralMesh = 7,
	MeshCollection = 8
}

/// <summary>A reference from the data files to a model or texture, by name.</summary>
sealed class ArtResource
{
	public const int Size = 84;

	public string Name;
	public ArtResourceType Type;

	/// <summary>Frames per second of an animated mesh.</summary>
	public int FramesPerSecond;

	public bool IsModel => Type is ArtResourceType.TerrainMesh or ArtResourceType.Mesh or ArtResourceType.AnimatingMesh or ArtResourceType.MeshCollection;

	/// <summary>Null when the slot is empty.</summary>
	public static ArtResource Read( ReadOnlySpan<byte> record, int offset )
	{
		var data = record.Slice( offset, Size );
		var name = ByteReader.FixedString( data[..64] );
		if ( name.Length == 0 )
			return null;

		var resource = new ArtResource { Name = name, Type = (ArtResourceType)data[80] };
		if ( resource.Type == ArtResourceType.AnimatingMesh )
			resource.FramesPerSecond = BinaryPrimitives.ReadInt32LittleEndian( data[72..] );

		return resource;
	}
}

[Flags]
enum TerrainFlags : uint
{
	Solid = 0x1,
	Impenetrable = 0x2,
	Ownable = 0x4,
	Room = 0x10,
	Torch = 0x40,
	Water = 0x80,
	Lava = 0x100,
	ConstructionWater = 0x1000,
	ConstructionQuad = 0x2000,
	AllowRoomWalls = 0x10000,
	RandomTexture = 0x40000
}

sealed class TerrainType
{
	public const int RecordSize = 552;

	public int Id;
	public string Name;
	public TerrainFlags Flags;
	public ArtResource Complete;
	public ArtResource Side;
	public ArtResource Top;

	/// <summary>How high torches hang on this terrain, in tiles above the floor's underside.</summary>
	public float LightHeight;

	public bool IsSolid => Flags.HasFlag( TerrainFlags.Solid );

	public static TerrainType Read( ReadOnlySpan<byte> record ) => new()
	{
		Name = ByteReader.FixedString( record[..32] ),
		Complete = ArtResource.Read( record, 32 ),
		Side = ArtResource.Read( record, 116 ),
		Top = ArtResource.Read( record, 200 ),
		LightHeight = KwdFile.Fixed( record[396..] ),
		Flags = (TerrainFlags)BinaryPrimitives.ReadUInt32LittleEndian( record[400..] ),
		Id = record[470]
	};
}

enum TileConstruction
{
	Complete = 1,
	Quad = 2,
	ThreeByThree = 3,
	ThreeByThreeRotated = 4,
	Normal = 5,
	CenterPool = 6,
	DoubleQuad = 7,
	FiveByFiveRotated = 8,
	HeroGate = 9,
	HeroGateTile = 10,
	HeroGateTwoByTwo = 11,
	HeroGateFrontEnd = 12,
	HeroGateThreeByOne = 13
}

[Flags]
enum RoomFlags : uint
{
	PlaceableOnLand = 0x4,
	HasWalls = 0x8
}

sealed class RoomType
{
	public const int RecordSize = 1055;

	public int Id;
	public string Name;
	public int TerrainId;
	public TileConstruction Construction;
	public RoomFlags Flags;
	public ArtResource Complete;
	public ArtResource Torch;

	/// <summary>How high on the wall the room hangs its torches, in tiles above the floor's underside.</summary>
	public float TorchHeight;

	/// <summary>Bridges are the rooms that are not built on land, the terrain they cross shows through.</summary>
	public bool IsBridge => !Flags.HasFlag( RoomFlags.PlaceableOnLand );

	public static RoomType Read( ReadOnlySpan<byte> record ) => new()
	{
		Name = ByteReader.FixedString( record[..32] ),
		Complete = ArtResource.Read( record, 200 ),
		Flags = (RoomFlags)BinaryPrimitives.ReadUInt32LittleEndian( record[880..] ),
		TorchHeight = BinaryPrimitives.ReadInt16LittleEndian( record[896..] ) / 4096f,
		Id = record[914],
		TerrainId = record[916],
		Construction = (TileConstruction)record[917],
		Torch = ArtResource.Read( record, 967 )
	};
}

/// <summary>Something the data files give an id, a name and a model: an object, creature, door or trap.</summary>
sealed class ThingType
{
	public int Id;
	public string Name;
	public ArtResource Model;

	public const int ObjectRecordSize = 894;
	public const int CreatureRecordSize = 5449;
	public const int DoorRecordSize = 616;
	public const int TrapRecordSize = 579;

	public static ThingType ReadObject( ReadOnlySpan<byte> record ) => Read( record, 858, 32 );

	/// <summary>Creatures stand in their first idle animation, or walk on the spot when they have none.</summary>
	public static ThingType ReadCreature( ReadOnlySpan<byte> record ) => Read( record, 3318, 1712, 116 );

	/// <summary>Doors are shown shut. A few have a plain model instead of an animation.</summary>
	public static ThingType ReadDoor( ReadOnlySpan<byte> record ) => Read( record, 580, 452, 32 );

	public static ThingType ReadTrap( ReadOnlySpan<byte> record ) => Read( record, 524, 32 );

	static ThingType Read( ReadOnlySpan<byte> record, int idOffset, params int[] modelOffsets )
	{
		var type = new ThingType { Id = record[idOffset], Name = ByteReader.FixedString( record[..32] ) };

		foreach ( var offset in modelOffsets )
		{
			type.Model = ArtResource.Read( record, offset );
			if ( type.Model is { IsModel: true } )
				break;

			type.Model = null;
		}

		return type;
	}
}

/// <summary>The rules shared by every level: what the terrains, rooms and things are and which models they use.</summary>
sealed class Catalog
{
	public Dictionary<int, TerrainType> Terrain { get; } = [];
	public Dictionary<int, RoomType> Rooms { get; } = [];
	public Dictionary<int, RoomType> RoomsByTerrain { get; } = [];
	public Dictionary<int, ThingType> Objects { get; } = [];
	public Dictionary<int, ThingType> Creatures { get; } = [];
	public Dictionary<int, ThingType> Doors { get; } = [];
	public Dictionary<int, ThingType> Traps { get; } = [];

	public TerrainType Water { get; private set; }
	public TerrainType Lava { get; private set; }

	/// <param name="read">Reads one of the data files in the editor folder by name.</param>
	public Catalog( Func<string, byte[]> read )
	{
		foreach ( var record in KwdFile.ReadRecords( read( "Terrain.kwd" ), KwdFile.Terrain, TerrainType.RecordSize ) )
		{
			var terrain = TerrainType.Read( record );
			Terrain[terrain.Id] = terrain;

			if ( terrain.Flags.HasFlag( TerrainFlags.Water ) ) Water ??= terrain;
			if ( terrain.Flags.HasFlag( TerrainFlags.Lava ) ) Lava ??= terrain;
		}

		foreach ( var record in KwdFile.ReadRecords( read( "Rooms.kwd" ), KwdFile.Rooms, RoomType.RecordSize ) )
		{
			var room = RoomType.Read( record );
			Rooms[room.Id] = room;
			RoomsByTerrain[room.TerrainId] = room;
		}

		Read( read( "Objects.kwd" ), KwdFile.Objects, ThingType.ObjectRecordSize, Objects, ThingType.ReadObject );
		Read( read( "Creatures.kwd" ), KwdFile.Creatures, ThingType.CreatureRecordSize, Creatures, ThingType.ReadCreature );
		Read( read( "Doors.kwd" ), KwdFile.Doors, ThingType.DoorRecordSize, Doors, ThingType.ReadDoor );
		Read( read( "Traps.kwd" ), KwdFile.Traps, ThingType.TrapRecordSize, Traps, ThingType.ReadTrap );
	}

	delegate ThingType RecordReader( ReadOnlySpan<byte> record );

	static void Read( byte[] file, int id, int recordSize, Dictionary<int, ThingType> types, RecordReader reader )
	{
		foreach ( var record in KwdFile.ReadRecords( file, id, recordSize ) )
		{
			var type = reader( record );
			types[type.Id] = type;
		}
	}

	/// <summary>The room a terrain is the floor of, or null.</summary>
	public RoomType RoomOf( TerrainType terrain )
	{
		return terrain is not null && terrain.Flags.HasFlag( TerrainFlags.Room ) ? RoomsByTerrain.GetValueOrDefault( terrain.Id ) : null;
	}
}

enum ThingKind
{
	Object = 194,
	Trap = 195,
	Door = 196,
	NeutralCreature = 198,
	GoodCreature = 199,
	KeeperCreature = 200,
	DeadBody = 202,
	Room = 204
}

/// <summary>
/// Something placed on a level. Positions are in tiles. Hero parties and the other things that only
/// appear once a level's script asks for them are left out.
/// </summary>
readonly record struct LevelThing( ThingKind Kind, int X, int Y, int TypeId, int Owner );

readonly record struct LevelTile( byte Terrain, byte Owner, byte Bridge );

/// <summary>A level's tiles and the things placed on them, from its Map and Things files.</summary>
sealed class LevelFile
{
	public const int BridgeOverLava = 2;

	public int Width { get; }
	public int Height { get; }
	public LevelTile[] Tiles { get; }
	public List<LevelThing> Things { get; } = [];

	public LevelFile( byte[] map, byte[] things )
	{
		var chunk = KwdFile.ReadChunk( map, KwdFile.Map );
		Width = chunk.Count;
		Height = chunk.Height;

		if ( Width <= 0 || Height <= 0 || (long)Width * Height * 4 > chunk.Data.Length )
			throw new InvalidDataException( "Bad map size" );

		Tiles = new LevelTile[Width * Height];
		for ( int i = 0; i < Tiles.Length; i++ )
			Tiles[i] = new LevelTile( chunk.Data[i * 4], chunk.Data[i * 4 + 1], chunk.Data[i * 4 + 2] );

		if ( things is not null )
			ReadThings( KwdFile.ReadChunk( things, KwdFile.Things ) );
	}

	public bool Contains( int x, int y ) => x >= 0 && y >= 0 && x < Width && y < Height;

	public LevelTile this[int x, int y] => Tiles[y * Width + x];

	void ReadThings( KwdFile.Chunk chunk )
	{
		var reader = new ByteReader( chunk.Data );

		for ( int i = 0; i < chunk.Count && !reader.AtEnd; i++ )
		{
			var kind = (ThingKind)reader.ReadInt32();
			int size = reader.ReadInt32();
			var data = chunk.Data.AsSpan( reader.Position, size );
			reader.Position += size;

			// Where each kind keeps the id of what it is, and of who owns it
			switch ( kind )
			{
				case ThingKind.Object: Add( kind, data, 22, 23 ); break;
				case ThingKind.Trap: Add( kind, data, 13, 14 ); break;
				case ThingKind.Door: Add( kind, data, 14, 15 ); break;
				case ThingKind.NeutralCreature: Add( kind, data, 22, -1 ); break;
				case ThingKind.GoodCreature: Add( kind, data, 28, -1 ); break;
				case ThingKind.KeeperCreature: Add( kind, data, 26, 27 ); break;
				case ThingKind.DeadBody: Add( kind, data, 14, 15 ); break;
				case ThingKind.Room: Add( kind, data, 18, 19 ); break;
			}
		}
	}

	void Add( ThingKind kind, ReadOnlySpan<byte> data, int typeOffset, int ownerOffset )
	{
		if ( data.Length <= Math.Max( typeOffset, ownerOffset ) )
			return;

		Things.Add( new LevelThing(
			kind,
			BinaryPrimitives.ReadInt32LittleEndian( data ),
			BinaryPrimitives.ReadInt32LittleEndian( data[4..] ),
			data[typeOffset],
			ownerOffset < 0 ? 0 : data[ownerOffset] ) );
	}
}
