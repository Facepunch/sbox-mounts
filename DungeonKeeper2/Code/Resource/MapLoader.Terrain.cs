namespace DungeonKeeper2;

sealed partial class MapLoader
{
	/// <summary>Water and lava lie a little below the floor.</summary>
	const float LiquidHeight = -0.07f;

	const float WaterOpacity = 0.6f;

	/// <summary>The hero lair's terrain names no floor model of its own.</summary>
	const int HeroLairTerrain = 35;
	const string HeroLairFloor = "hero_outpost_floor";

	const string DefaultTorch = "Torch1";

	/// <summary>
	/// A quarter of a tile, by the way it lies from the tile's centre. Floors are laid as four quarter
	/// pieces, each chosen by the neighbours on its two sides and across its corner.
	/// </summary>
	readonly record struct Quarter( int X, int Y, int Index )
	{
		public static readonly Quarter[] All = [new( -1, -1, 0 ), new( 1, -1, 1 ), new( -1, 1, 2 ), new( 1, 1, 3 )];
	}

	/// <summary>Tells whether the tile this far from the one being built belongs with it.</summary>
	delegate bool Neighbour( int dx, int dy );

	/// <summary>What is drawn on a tile: its terrain, or for a bridge the water or lava it crosses. Null under rooms.</summary>
	TerrainType DrawnTerrain( int x, int y )
	{
		var terrain = TerrainAt( x, y );
		if ( _catalog.RoomOf( terrain ) is not { } room )
			return terrain;

		if ( !room.IsBridge )
			return null;

		return _level[x, y].Bridge == LevelFile.BridgeOverLava ? _catalog.Lava : _catalog.Water;
	}

	bool IsTerrain( int x, int y, TerrainType terrain )
	{
		return _level.Contains( x, y ) && (_level[x, y].Terrain == terrain.Id || DrawnTerrain( x, y ) == terrain);
	}

	/// <summary>Picks the same variation every time for a tile, and a different one for its neighbours.</summary>
	static int Variation( int x, int y ) => ((x * 73856093) ^ (y * 19349663)) & 0x7FFFFFFF;

	void BuildTerrain()
	{
		for ( int y = 0; y < _level.Height; y++ )
		{
			for ( int x = 0; x < _level.Width; x++ )
			{
				if ( DrawnTerrain( x, y ) is not { } terrain )
					continue;

				BuildTop( x, y, terrain );

				if ( terrain.IsSolid )
					BuildSides( x, y, terrain );
			}
		}
	}

	void BuildTop( int x, int y, TerrainType terrain )
	{
		int variation = terrain.Flags.HasFlag( TerrainFlags.RandomTexture ) ? Variation( x, y ) : 0;

		if ( terrain.Flags.HasFlag( TerrainFlags.ConstructionWater ) )
		{
			BuildLiquid( x, y, terrain );
		}
		else if ( terrain.Flags.HasFlag( TerrainFlags.ConstructionQuad ) )
		{
			BuildQuadTop( x, y, terrain );
		}
		else if ( (terrain.IsSolid ? terrain.Top : terrain.Complete) is { } model )
		{
			AddPiece( model.Name, x, y, variation: variation );
		}
	}

	/// <summary>
	/// Terrain whose pieces show its edges: claimed floor and the tops of reinforced walls, which
	/// are also modelled once per player in that player's colours.
	/// </summary>
	void BuildQuadTop( int x, int y, TerrainType terrain )
	{
		var model = terrain.Complete?.Name ?? (terrain.Id == HeroLairTerrain ? HeroLairFloor : null);
		if ( model is null )
			return;

		if ( terrain.Flags.HasFlag( TerrainFlags.Ownable ) && terrain.Id != HeroLairTerrain )
		{
			var owned = $"{model}{_level[x, y].Owner - 1}_";
			model = Host.HasModel( $"{owned}0" ) ? owned : $"{model}0_";
		}

		// Solid tiles run on into any other solid tile
		bool solid = terrain.IsSolid;
		bool Same( int dx, int dy ) => IsTerrain( x + dx, y + dy, terrain ) || (solid && TerrainAt( x + dx, y + dy ) is { IsSolid: true });

		foreach ( var quarter in Quarter.All )
		{
			bool vertical = Same( 0, quarter.Y );
			bool horizontal = Same( quarter.X, 0 );

			// Piece 0 and 4 are the two edges, which one depends on the way the quarter is turned
			int piece;
			if ( vertical && horizontal ) piece = Same( quarter.X, quarter.Y ) ? 3 : 2;
			else if ( !vertical && !horizontal ) piece = 1;
			else piece = vertical == (quarter.X == quarter.Y) ? 4 : 0;

			AddPiece( $"{model}{piece}", x + quarter.X * 0.25f, y + quarter.Y * 0.25f, EdgedQuarterAngles[quarter.Index] );
		}
	}

	static readonly float[] EdgedQuarterAngles = [180f, 90f, -90f, 0f];

	/// <summary>
	/// The bed of a river or lake, which comes as whole tile pieces for its middle, its straight banks
	/// and its corners, and as quarters for everything else. The surface is a flat sheet over it.
	/// </summary>
	void BuildLiquid( int x, int y, TerrainType terrain )
	{
		bool lava = terrain.Flags.HasFlag( TerrainFlags.Lava );
		if ( terrain.Top is { } surface )
		{
			var material = lava
				? Host.GetMaterial( surface.Name, KmfMaterialFlags.Bright )
				: Host.GetMaterial( surface.Name, KmfMaterialFlags.Translucent, WaterOpacity );

			AddSurface( material, x, y, LiquidHeight );
		}

		if ( terrain.Complete is not { } bed )
			return;

		bool Same( int dx, int dy ) => IsTerrain( x + dx, y + dy, terrain );

		bool n = Same( 0, -1 ), e = Same( 1, 0 ), s = Same( 0, 1 ), w = Same( -1, 0 );
		bool ne = Same( 1, -1 ), se = Same( 1, 1 ), sw = Same( -1, 1 ), nw = Same( -1, -1 );

		int piece = -1;
		float angle = 0f;

		if ( n && e && s && w )
		{
			// Open water, or a bank that turns away at one corner
			int corners = (ne ? 1 : 0) + (se ? 1 : 0) + (sw ? 1 : 0) + (nw ? 1 : 0);
			if ( corners == 4 ) piece = 3;
			else if ( corners == 3 ) (piece, angle) = (2, !sw ? 180f : !ne ? 0f : !se ? -90f : 90f);
		}
		else if ( !e && s && sw && w && nw && n ) (piece, angle) = (0, 90f);
		else if ( !s && w && nw && n && ne && e ) (piece, angle) = (0, 0f);
		else if ( !w && n && ne && e && se && s ) (piece, angle) = (0, -90f);
		else if ( !n && e && se && s && sw && w ) (piece, angle) = (0, 180f);
		else if ( !n && !nw && !w && s && se && e ) (piece, angle) = (1, -90f);
		else if ( !n && !ne && !e && sw && s && w ) (piece, angle) = (1, 180f);
		else if ( !s && !se && !e && n && w && nw ) (piece, angle) = (1, 90f);
		else if ( !s && !sw && !w && n && ne && e ) (piece, angle) = (1, 0f);

		if ( piece >= 0 )
			AddPiece( $"{bed.Name}{piece}", x, y, angle );
		else
			AddQuarters( bed.Name, x, y, Same, QuarterAngles, firstPiece: 4, turn: 180f );
	}

	/// <summary>The turn of a quarter piece, by quarter, for an inner corner, an edge along x, an edge along y and an outer corner.</summary>
	static readonly float[][] QuarterAngles =
	[
		[-90f, 0f, 90f, 90f],
		[180f, 0f, -90f, 0f],
		[0f, 180f, 90f, 180f],
		[90f, 180f, -90f, -90f]
	];

	/// <summary>Stone bridges turn some of their edges the other way.</summary>
	static readonly float[][] StoneBridgeQuarterAngles =
	[
		[-90f, 180f, 90f, 90f],
		[180f, 0f, 90f, 0f],
		[0f, 180f, -90f, 180f],
		[90f, 0f, -90f, -90f]
	];

	/// <summary>
	/// Lay a tile as four quarter pieces: 3 where the tile is surrounded, 2 at an inner corner,
	/// 0 along an edge and 1 at an outer corner.
	/// </summary>
	void AddQuarters( string model, int x, int y, Neighbour same, float[][] angles, int firstPiece = 0, float turn = 0f )
	{
		foreach ( var quarter in Quarter.All )
		{
			bool vertical = same( 0, quarter.Y );
			bool horizontal = same( quarter.X, 0 );

			int piece;
			float angle;

			if ( vertical && horizontal )
			{
				piece = same( quarter.X, quarter.Y ) ? 3 : 2;
				angle = angles[quarter.Index][0];
			}
			else if ( horizontal )
			{
				piece = 0;
				angle = angles[quarter.Index][1];
			}
			else if ( vertical )
			{
				piece = 0;
				angle = angles[quarter.Index][2];
			}
			else
			{
				piece = 1;
				angle = angles[quarter.Index][3];
			}

			AddPiece( $"{model}{firstPiece + piece}", x + quarter.X * 0.25f, y + quarter.Y * 0.25f, angle + turn );
		}
	}

	/// <summary>The faces of a solid tile, towards each neighbour that is not solid.</summary>
	void BuildSides( int x, int y, TerrainType terrain )
	{
		int variation = terrain.Flags.HasFlag( TerrainFlags.RandomTexture ) ? Variation( x, y ) : 0;

		foreach ( var facing in Facing.All )
		{
			int nx = x + facing.X;
			int ny = y + facing.Y;
			if ( IsSolid( nx, ny ) )
				continue;

			// A room that has walls of its own dresses the rock around it
			if ( terrain.Flags.HasFlag( TerrainFlags.AllowRoomWalls ) && _roomAt[ny * _level.Width + nx] is { HasWalls: true } room )
				AddRoomWall( room, nx, ny, facing );
			else if ( terrain.Side is { } side )
				AddPiece( side.Name, x, y, facing.Angle, variation: variation );
		}
	}

	static bool HasTorches( TerrainType terrain )
	{
		if ( terrain is null || !terrain.Flags.HasFlag( TerrainFlags.Torch ) )
			return false;

		return terrain.Flags.HasFlag( TerrainFlags.Impenetrable ) || terrain.Side is null || terrain.Top is null;
	}

	/// <summary>
	/// Torches hang on the walls beside every other tile, the same way round as the game hangs them:
	/// along rows on odd columns and along columns on even rows.
	/// </summary>
	void BuildTorches()
	{
		Facing[] both = [Facing.North, Facing.West, Facing.South, Facing.East];
		Facing[] alongRows = [Facing.North, Facing.South];
		Facing[] alongColumns = [Facing.West, Facing.East];

		for ( int y = 0; y < _level.Height; y++ )
		{
			for ( int x = 0; x < _level.Width; x++ )
			{
				if ( IsSolid( x, y ) )
					continue;

				bool rows = x % 2 != 0;
				bool columns = y % 2 == 0;
				if ( !rows && !columns )
					continue;

				foreach ( var facing in rows && columns ? both : rows ? alongRows : alongColumns )
				{
					var wall = TerrainAt( x + facing.X, y + facing.Y );
					if ( !HasTorches( wall ) )
						continue;

					AddTorch( x, y, facing, wall );
					break;
				}
			}
		}
	}

	void AddTorch( int x, int y, Facing towards, TerrainType wall )
	{
		var room = _roomAt[y * _level.Width + x]?.Type;
		var model = room is null ? DefaultTorch : room.Torch?.Name;

		// Heights in the data are from the underside of the floor, a tile below where things stand
		float height = (room is null ? wall.LightHeight : room.TorchHeight) - 1f;
		if ( height <= 0f ) height = 0.5f;

		// The torch model sticks out to the east of its origin
		float angle = towards == Facing.West ? 0f : towards == Facing.North ? -90f : towards == Facing.South ? 90f : 180f;

		if ( model is not null )
			AddPiece( model, x + towards.X * 0.5f, y + towards.Y * 0.5f, angle, height + 1f );

		var go = new GameObject( true, "Torch" ) { Parent = _root };
		go.WorldPosition = World( x + towards.X * 0.375f, y + towards.Y * 0.375f, height + 0.2f );

		var light = go.AddComponent<PointLight>();
		light.LightColor = new Color( 1f, 0.72f, 0.42f );
		light.Radius = Tile * 3.5f;
		light.Shadows = false;
	}
}
