namespace DungeonKeeper2;

sealed partial class MapLoader
{
	/// <summary>A run of a room's tiles along one wall, the tiles in order from the west or the north.</summary>
	readonly record struct WallSection( Facing Facing, List<(int X, int Y)> Tiles );

	/// <summary>Touching tiles of one kind of room.</summary>
	sealed class RoomInstance( RoomType type )
	{
		public RoomType Type { get; } = type;

		/// <summary>Row by row from the top left, the order the game numbers a room's pieces in.</summary>
		public List<(int X, int Y)> Tiles { get; } = [];
		public HashSet<(int X, int Y)> TileSet { get; } = [];
		public List<WallSection> Walls { get; } = [];

		public bool HasWalls => Type.Flags.HasFlag( RoomFlags.HasWalls );

		public bool Contains( int x, int y ) => TileSet.Contains( (x, y) );

		/// <summary>A tile with the room on every side of it.</summary>
		public bool IsInside( int x, int y )
		{
			for ( int dy = -1; dy <= 1; dy++ )
			{
				for ( int dx = -1; dx <= 1; dx++ )
				{
					if ( !Contains( x + dx, y + dy ) )
						return false;
				}
			}

			return true;
		}
	}

	readonly List<RoomInstance> _rooms = [];
	RoomInstance[] _roomAt;

	/// <summary>Stands in for the floors of rooms that are not built yet, so they leave no hole.</summary>
	const int PlainFloorTerrain = 3;

	void FindRooms()
	{
		_roomAt = new RoomInstance[_level.Width * _level.Height];
		var pending = new Stack<(int X, int Y)>();

		for ( int y = 0; y < _level.Height; y++ )
		{
			for ( int x = 0; x < _level.Width; x++ )
			{
				if ( _roomAt[y * _level.Width + x] is not null || _catalog.RoomOf( TerrainAt( x, y ) ) is not { } type )
					continue;

				var room = new RoomInstance( type );
				_rooms.Add( room );
				pending.Push( (x, y) );

				while ( pending.TryPop( out var tile ) )
				{
					int index = tile.Y * _level.Width + tile.X;
					if ( !_level.Contains( tile.X, tile.Y ) || _roomAt[index] is not null || _catalog.RoomOf( TerrainAt( tile.X, tile.Y ) ) != type )
						continue;

					_roomAt[index] = room;
					room.Tiles.Add( tile );
					room.TileSet.Add( tile );

					foreach ( var facing in Facing.All )
						pending.Push( (tile.X + facing.X, tile.Y + facing.Y) );
				}

				room.Tiles.Sort( ( a, b ) => a.Y != b.Y ? a.Y.CompareTo( b.Y ) : a.X.CompareTo( b.X ) );

				if ( room.HasWalls )
					FindWalls( room );
			}
		}
	}

	/// <summary>A room has a wall wherever the tile behind is rock that takes a room's walls.</summary>
	bool HasWall( int x, int y, Facing facing )
	{
		return TerrainAt( x - facing.X, y - facing.Y ) is { IsSolid: true } terrain && terrain.Flags.HasFlag( TerrainFlags.AllowRoomWalls );
	}

	void FindWalls( RoomInstance room )
	{
		foreach ( var facing in Facing.All )
		{
			// Walls that face north or south run from west to east, the others from north to south
			var step = facing.X == 0 ? (X: 1, Y: 0) : (X: 0, Y: 1);
			var done = new HashSet<(int, int)>();

			foreach ( var tile in room.Tiles )
			{
				if ( done.Contains( tile ) || !HasWall( tile.X, tile.Y, facing ) )
					continue;

				var section = new WallSection( facing, [] );
				for ( var next = tile; room.Contains( next.X, next.Y ) && HasWall( next.X, next.Y, facing ); next = (next.X + step.X, next.Y + step.Y) )
				{
					section.Tiles.Add( next );
					done.Add( next );
				}

				room.Walls.Add( section );
			}
		}
	}

	/// <summary>
	/// The wall a room puts on the rock beside one of its tiles. The ends of a wall are two half width
	/// pieces, capped where the wall stops, and the tiles between alternate two full width pieces.
	/// </summary>
	void AddRoomWall( RoomInstance room, int x, int y, Facing facing )
	{
		if ( room.Type.Complete is not { } resource )
			return;

		foreach ( var section in room.Walls )
		{
			if ( section.Facing != facing )
				continue;

			int index = section.Tiles.IndexOf( (x, y) );
			if ( index < 0 )
				continue;

			bool first = index == 0;
			bool last = index == section.Tiles.Count - 1;
			float angle = facing.Angle + 180f;

			if ( !first && !last )
			{
				AddPiece( $"{resource.Name}{(index % 2 == 0 ? 7 : 8)}", x, y, angle );
				return;
			}

			// The half pieces sit either side of the middle of the wall's face, on the rock's tile
			bool flipped = facing == Facing.East || facing == Facing.North;
			float side = flipped ? -0.25f : 0.25f;
			var rock = (X: x - facing.X, Y: y - facing.Y);
			var turn = Rotation.FromYaw( facing.Angle );

			void AddHalf( int piece, float across )
			{
				// Offsets are given for a north facing wall, east is the world's y and south its x
				var offset = turn * new Vector3( -0.75f, across, 0f );
				AddPiece( $"{resource.Name}{piece}", rock.X + offset.y, rock.Y + offset.x, angle );
			}

			AddHalf( first ? (flipped ? 5 : 4) : 6, side );
			AddHalf( last ? (flipped ? 4 : 5) : 6, -side );
			return;
		}
	}

	void BuildRooms()
	{
		foreach ( var room in _rooms )
		{
			if ( room.Type.Complete is not { } resource )
				continue;

			switch ( room.Type.Construction )
			{
				case TileConstruction.Normal:
					BuildNormalRoom( room, resource.Name );
					break;

				case TileConstruction.Quad:
					var angles = room.Type.Name.Contains( "Stone Bridge", StringComparison.OrdinalIgnoreCase ) ? StoneBridgeQuarterAngles : QuarterAngles;
					foreach ( var (x, y) in room.Tiles )
						AddQuarters( resource.Name, x, y, ( dx, dy ) => room.Contains( x + dx, y + dy ), angles );
					break;

				case TileConstruction.DoubleQuad:
					BuildDoubleQuadRoom( room, resource.Name );
					break;

				case TileConstruction.ThreeByThree:
				case TileConstruction.HeroGateTwoByTwo:
					// One piece for each tile of the room, in order
					for ( int i = 0; i < room.Tiles.Count; i++ )
						AddPiece( $"{resource.Name}{i}", room.Tiles[i].X, room.Tiles[i].Y );
					break;

				case TileConstruction.FiveByFiveRotated:
					BuildFiveByFiveRoom( room, resource.Name );
					break;

				default:
					// The hero gates are not built yet
					if ( _catalog.Terrain.GetValueOrDefault( PlainFloorTerrain )?.Complete is { } floor )
					{
						foreach ( var (x, y) in room.Tiles )
							AddPiece( floor.Name, x, y );
					}
					break;
			}
		}
	}

	/// <summary>Quarter pieces round the edge and a whole tile piece wherever the room surrounds a tile.</summary>
	void BuildNormalRoom( RoomInstance room, string model )
	{
		// The workshop keeps its whole tile pieces apart, so that each stands alone among quarters
		bool spaced = room.Type.Name.Equals( "Work Shop", StringComparison.OrdinalIgnoreCase );
		var whole = new HashSet<(int, int)>();

		foreach ( var (x, y) in room.Tiles.OrderBy( t => t.X ).ThenBy( t => t.Y ) )
		{
			bool alone = !whole.Contains( (x, y - 1) ) && !whole.Contains( (x + 1, y) ) && !whole.Contains( (x, y + 1) ) && !whole.Contains( (x - 1, y) );

			if ( room.IsInside( x, y ) && (!spaced || alone) )
			{
				whole.Add( (x, y) );
				AddPiece( $"{model}9", x, y );
			}
			else
			{
				AddQuarters( model, x, y, ( dx, dy ) => room.Contains( x + dx, y + dy ), QuarterAngles );
			}
		}
	}

	/// <summary>
	/// The turn of a quarter piece of a room with a sunken middle, by quarter, for the pieces 12, 10
	/// beside the middle along x, 10 beside it along y, 11, 2, 1, 0 along y and 0 along x.
	/// </summary>
	static readonly float[][] DoubleQuadAngles =
	[
		[90f, -90f, 180f, -90f, 90f, 90f, 90f, 0f],
		[0f, 90f, 180f, 180f, 0f, 0f, -90f, 0f],
		[180f, -90f, 0f, 0f, 180f, 180f, 90f, 180f],
		[-90f, 90f, 0f, 90f, -90f, -90f, -90f, 180f]
	];

	/// <summary>
	/// Rooms with a floor in two levels: the prison, the combat pit and the temple. The tiles the room
	/// surrounds are its middle, and the tiles around those carry the step between the two.
	/// </summary>
	void BuildDoubleQuadRoom( RoomInstance room, string model )
	{
		bool hasDoor = room.Type.Name.Equals( "Prison", StringComparison.OrdinalIgnoreCase ) || room.Type.Name.Equals( "Combat Pit", StringComparison.OrdinalIgnoreCase );
		bool hasPool = room.Type.Name.Equals( "Temple", StringComparison.OrdinalIgnoreCase );
		bool doorPlaced = false;

		foreach ( var (x, y) in room.Tiles )
		{
			// The way into the middle is one piece, on the first tile that has the middle to its south
			if ( hasDoor && !doorPlaced && room.IsInside( x, y + 1 ) )
			{
				AddPiece( $"{model}14", x - 0.25f, y - 0.25f );
				doorPlaced = true;
				continue;
			}

			bool inside = room.IsInside( x, y );
			if ( inside && hasPool && _catalog.Water?.Top is { } water )
				AddSurface( Host.GetMaterial( water.Name, KmfMaterialFlags.Translucent, WaterOpacity ), x, y, LiquidHeight );

			foreach ( var quarter in Quarter.All )
			{
				var angles = DoubleQuadAngles[quarter.Index];
				bool vertical = room.Contains( x, y + quarter.Y );
				bool horizontal = room.Contains( x + quarter.X, y );
				bool diagonal = room.Contains( x + quarter.X, y + quarter.Y );
				bool verticalInside = room.IsInside( x, y + quarter.Y );
				bool horizontalInside = room.IsInside( x + quarter.X, y );
				bool diagonalInside = room.IsInside( x + quarter.X, y + quarter.Y );

				int piece;
				float angle = 0f;

				if ( inside ) piece = 13;
				else if ( verticalInside && horizontalInside ) (piece, angle) = (12, angles[0]);
				else if ( diagonalInside && horizontalInside ) (piece, angle) = (10, angles[1]);
				else if ( diagonalInside && verticalInside ) (piece, angle) = (10, angles[2]);
				else if ( horizontalInside && vertical && diagonal ) (piece, angle) = (10, angles[1]);
				else if ( verticalInside && horizontal && diagonal ) (piece, angle) = (10, angles[2]);
				else if ( diagonalInside ) (piece, angle) = (11, angles[3]);
				else if ( vertical && horizontal && diagonal ) piece = 3;
				else if ( vertical && horizontal ) (piece, angle) = (2, angles[4]);
				else if ( !vertical && !horizontal ) (piece, angle) = (1, angles[5]);
				else if ( vertical ) (piece, angle) = (0, angles[6]);
				else (piece, angle) = (0, angles[7]);

				AddPiece( $"{model}{piece}", x + quarter.X * 0.25f, y + quarter.Y * 0.25f, angle );
			}
		}
	}

	/// <summary>
	/// The dungeon heart: a ring of corner and side pieces, an inner ring of the same, and nothing
	/// in the middle, where the heart itself goes.
	/// </summary>
	void BuildFiveByFiveRoom( RoomInstance room, string model )
	{
		var start = (X: room.Tiles.Min( t => t.X ), Y: room.Tiles.Min( t => t.Y ));

		foreach ( var tile in room.Tiles )
		{
			int x = tile.X - start.X;
			int y = tile.Y - start.Y;
			bool outerX = x is 0 or 4;
			bool outerY = y is 0 or 4;
			bool innerX = x is 1 or 3;
			bool innerY = y is 1 or 3;

			int piece;
			float angle;

			if ( outerX && outerY ) (piece, angle) = (3, x == 0 ? (y == 0 ? 90f : 180f) : (y == 0 ? 0f : -90f));
			else if ( outerX ) (piece, angle) = (2, x == 0 ? 180f : 0f);
			else if ( outerY ) (piece, angle) = (2, y == 0 ? 90f : -90f);
			else if ( innerX && innerY ) (piece, angle) = (0, x == 1 ? (y == 1 ? 0f : 90f) : (y == 1 ? -90f : 180f));
			else if ( innerX ) (piece, angle) = (1, x == 1 ? 90f : -90f);
			else if ( innerY ) (piece, angle) = (1, y == 1 ? 0f : 180f);
			else continue;

			AddPiece( $"{model}{piece}", tile.X, tile.Y, angle );
		}
	}
}
