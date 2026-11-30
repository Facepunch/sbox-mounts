using System.Runtime.InteropServices;

namespace DungeonKeeper2;

/// <summary>
/// Turns a level into a scene. A level is a grid of tiles, and the game dresses each tile with small
/// models chosen by what is around it: a quarter of a floor, a wall face, the corner of a room.
/// Those pieces are gathered into one static model per block of tiles. The things placed on the
/// level stand on top as objects of their own, and the walls carry the game's torches.
/// </summary>
sealed partial class MapLoader( string name ) : SceneLoader<GameMount>
{
	/// <summary>Tiles along the side of a block of the level that is built as one model.</summary>
	const int BlockSize = 16;

	const float Tile = GameMount.TileSize;

	LevelFile _level;
	Catalog _catalog;
	GameObject _root;

	readonly Dictionary<string, List<KmfSurface>> _pieces = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(int X, int Y), Block> _blocks = [];

	sealed class MeshData
	{
		public readonly List<SimpleVertex> Vertices = [];
		public readonly List<int> Indices = [];
	}

	sealed class Block
	{
		public readonly Dictionary<Material, MeshData> Meshes = [];
		public readonly List<Vector3> CollisionVertices = [];
		public readonly List<int> CollisionIndices = [];
	}

	/// <summary>A compass direction on the level. North is towards the top of the map, where y is zero.</summary>
	readonly record struct Facing( int X, int Y, float Angle )
	{
		public static readonly Facing North = new( 0, -1, 0f );
		public static readonly Facing East = new( 1, 0, -90f );
		public static readonly Facing South = new( 0, 1, 180f );
		public static readonly Facing West = new( -1, 0, 90f );

		/// <summary>The four of them, with the turn that faces a north facing model each way.</summary>
		public static readonly Facing[] All = [North, East, South, West];
	}

	protected override void BuildScene()
	{
		_catalog = Host.Catalog;
		_level = Host.ReadLevel( name );
		_root = new GameObject( true, name );

		try
		{
			FindRooms();
			BuildTerrain();
			BuildRooms();
			BuildTorches();
			CreateBlockObjects();
			SpawnThings();
			CreateSpawnPoints();

			var ambient = new GameObject( true, "Ambient Light" ) { Parent = _root };
			ambient.AddComponent<AmbientLight>().Color = new Color( 0.3f, 0.28f, 0.26f );
		}
		finally
		{
			_pieces.Clear();
			_blocks.Clear();
			_rooms.Clear();
			_roomAt = null;
		}
	}

	/// <summary>
	/// A place on the level in world space. Tiles are a unit apart and centred on whole numbers,
	/// height is in tiles above the floor.
	/// </summary>
	static Vector3 World( float x, float y, float height = 0f ) => new( y * Tile, x * Tile, height * Tile );

	/// <summary>
	/// Terrain pieces are modelled with the floor a tile above their origin. Placing them a tile down
	/// puts the floor at zero, where things stand.
	/// </summary>
	const float PieceHeight = -1f;

	TerrainType TerrainAt( int x, int y )
	{
		return _level.Contains( x, y ) ? _catalog.Terrain.GetValueOrDefault( _level[x, y].Terrain ) : null;
	}

	/// <summary>The edge of the level counts as solid, nothing is built facing it.</summary>
	bool IsSolid( int x, int y ) => TerrainAt( x, y ) is not { IsSolid: false };

	/// <summary>A model's surfaces, or null when the game has no such model.</summary>
	List<KmfSurface> GetPiece( string model )
	{
		if ( _pieces.TryGetValue( model, out var surfaces ) )
			return surfaces;

		try
		{
			var kmf = Host.ReadModel( model );
			if ( kmf is not null && kmf.Type != KmfType.Group )
				surfaces = KmfGeometry.Build( kmf );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't read model '{model}'" );
		}

		_pieces[model] = surfaces;
		return surfaces;
	}

	/// <summary>Add a model to the static geometry of the level.</summary>
	/// <param name="model">Name of the model.</param>
	/// <param name="x">Where its origin goes, in tiles.</param>
	/// <param name="y">Where its origin goes, in tiles.</param>
	/// <param name="angle">Degrees to turn it, anticlockwise seen from above.</param>
	/// <param name="height">Tiles to raise it above where terrain pieces go.</param>
	/// <param name="variation">Which of a surface's textures to use, for terrain that varies them.</param>
	void AddPiece( string model, float x, float y, float angle = 0f, float height = 0f, int variation = 0 )
	{
		if ( GetPiece( model ) is not { } surfaces )
			return;

		var origin = World( x, y, PieceHeight + height );
		var rotation = Rotation.FromYaw( angle );
		var block = GetBlock( x, y );

		foreach ( var surface in surfaces )
		{
			var material = Host.GetMaterial( surface.Material, variation );
			if ( material is null )
				continue;

			if ( !block.Meshes.TryGetValue( material, out var mesh ) )
				block.Meshes[material] = mesh = new MeshData();

			int first = mesh.Vertices.Count;
			int firstCollision = block.CollisionVertices.Count;

			foreach ( var vertex in surface.Vertices )
			{
				var position = origin + rotation * vertex.position;
				mesh.Vertices.Add( new SimpleVertex( position, rotation * vertex.normal, Vector3.Zero, vertex.texcoord ) );
				block.CollisionVertices.Add( position );
			}

			foreach ( var index in surface.Indices )
			{
				mesh.Indices.Add( first + index );
				block.CollisionIndices.Add( firstCollision + index );
			}
		}
	}

	Block GetBlock( float x, float y )
	{
		var key = ((int)MathF.Floor( (x + 0.5f) / BlockSize ), (int)MathF.Floor( (y + 0.5f) / BlockSize ));
		if ( !_blocks.TryGetValue( key, out var block ) )
			_blocks[key] = block = new Block();

		return block;
	}

	/// <summary>Add a flat, upward facing tile of a material that nothing collides with: the surface of water or lava.</summary>
	void AddSurface( Material material, int x, int y, float height )
	{
		if ( material is null )
			return;

		var block = GetBlock( x, y );
		if ( !block.Meshes.TryGetValue( material, out var mesh ) )
			block.Meshes[material] = mesh = new MeshData();

		int first = mesh.Vertices.Count;
		mesh.Vertices.Add( new SimpleVertex( World( x - 0.5f, y - 0.5f, height ), Vector3.Up, Vector3.Zero, new Vector2( 0f, 0f ) ) );
		mesh.Vertices.Add( new SimpleVertex( World( x + 0.5f, y - 0.5f, height ), Vector3.Up, Vector3.Zero, new Vector2( 1f, 0f ) ) );
		mesh.Vertices.Add( new SimpleVertex( World( x + 0.5f, y + 0.5f, height ), Vector3.Up, Vector3.Zero, new Vector2( 1f, 1f ) ) );
		mesh.Vertices.Add( new SimpleVertex( World( x - 0.5f, y + 0.5f, height ), Vector3.Up, Vector3.Zero, new Vector2( 0f, 1f ) ) );

		// East is +y and south is +x in the world, so going round the tile this way faces the quad up
		mesh.Indices.AddRange( [first, first + 2, first + 1, first, first + 3, first + 2] );
	}

	void CreateBlockObjects()
	{
		foreach ( var (key, block) in _blocks )
		{
			if ( block.Meshes.Count == 0 )
				continue;

			var builder = Model.Builder.WithName( $"dk2/maps/{name.ToLowerInvariant()}/block_{key.X}_{key.Y}" );

			foreach ( var (material, data) in block.Meshes )
			{
				var vertices = CollectionsMarshal.AsSpan( data.Vertices ).ToArray();

				var mesh = new Mesh( material );
				mesh.CreateVertexBuffer( vertices.Length, vertices );
				mesh.CreateIndexBuffer( data.Indices.Count, data.Indices.ToArray() );
				mesh.Bounds = BBox.FromPoints( vertices.Select( x => x.position ) );
				builder.AddMesh( mesh );
			}

			if ( block.CollisionIndices.Count > 0 )
			{
				builder.AddCollisionMesh( block.CollisionVertices, block.CollisionIndices );
				builder.AddTraceMesh( block.CollisionVertices, block.CollisionIndices );
			}

			var model = builder.Create();
			var go = new GameObject( true, $"Block {key.X} {key.Y}" ) { Parent = _root };
			go.AddComponent<ModelRenderer>().Model = model;

			if ( block.CollisionIndices.Count > 0 )
			{
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
			}
		}
	}
}
