using WorldAtWar.Formats;

namespace WorldAtWar;

/// <summary>The light that the makers of a map painted on its walls.</summary>
sealed class MapLight
{
	/// <summary>The game's shaders for everything that isn't a wall double what the grid says.</summary>
	const float GridPower = 2;
	/// <summary>Points for every 1024 units. The map has more, but these are close enough to see no difference.</summary>
	const int Density = 11;
	/// <summary>Bigger maps have them further apart, or they'd take too much memory.</summary>
	const int MostPoints = 150000;
	const int LightTile = 8, DistanceTile = 16;
	/// <summary>How far above and below where zombies walk there are points.</summary>
	const float Above = 420, Below = 90;
	/// <summary>How far outside of the points things are lit like at the edge.</summary>
	const float Beyond = 20000;

	/// <summary>Light around a point, from all that's painted.</summary>
	/// <param name="Lamps">And the lamps that shine on it, with how much each counts.</param>
	sealed record Point( float[] Hull, Vector3 At, (byte Lamp, float Share)[] Lamps );

	WallLight[] _walls = [];
	/// <summary>The light on the walls without power, and with it when that changes anything.</summary>
	byte[][] _dark, _powered;
	Texture[] _textures = [];
	ZoneGrid _grid;
	MapLamps _lamps;
	BBox _area;
	IndirectLightVolume _volume;
	bool _isPowered;
	readonly List<Texture> _volumes = [];
	readonly Dictionary<(ZoneMaterial, int), Material> _materials = [];

	/// <summary>Give back its room on the graphics card.</summary>
	public void Clear()
	{
		foreach ( var texture in _textures.Concat( _volumes ) ) texture?.Dispose();
		_textures = [];
		_volumes.Clear();
		_materials.Clear();
	}

	public bool Has( int sheet ) => sheet < _walls.Length && _walls[sheet] is not null;

	/// <summary>Safe on any thread, and slow.</summary>
	/// <param name="walked">Where zombies walk.</param>
	public static MapLight Read( ZoneAssets assets, BBox walked )
	{
		var world = assets.World;
		return new() { _grid = world.Grid, _area = AreaOf( walked ), _lamps = new( assets.Lamps, assets.Entities ), _walls = world.Sheets.Select( ( x, i ) => WallLight.Read( x, world.Reaches[i] ) ).ToArray() };
	}

	/// <summary>Paint the lamps on the walls, once everything is known that they shine on.</summary>
	public void Paint( IEnumerable<(ModelPiece Piece, Transform At, int Sheet, int Lamp)> pieces )
	{
		var bySheet = pieces.Where( x => Has( x.Sheet ) ).GroupBy( x => x.Sheet ).ToArray();
		Sandbox.Utility.Parallel.ForEach( bySheet, sheet =>
		{
			foreach ( var (piece, at, _, lamp) in sheet ) _walls[sheet.Key].Add( piece, at, lamp, _lamps );
		} );
		_dark = _walls.Select( x => x?.Finish( _lamps, false ) ).ToArray();
		if ( _lamps.Changes ) _powered = _walls.Select( x => x?.Finish( _lamps, true ) ).ToArray();
	}

	/// <summary>Show the light with or without power. The map has to be there already.</summary>
	public void Switch( bool powered )
	{
		if ( powered == _isPowered || _powered is null || _textures.Length == 0 ) return;
		_isPowered = powered;
		for ( int i = 0; i < _textures.Length; i++ ) _textures[i]?.Update( (powered ? _powered : _dark)[i] );
		_ = SwitchGrid( powered );
	}

	async Task SwitchGrid( bool powered )
	{
		if ( !_volume.IsValid() ) return;
		var (area, count) = (_volume.Bounds, _volume.ProbeCounts);
		byte[] light = null;
		await GameTask.RunInThreadAsync( () => light = Shine( ReadPoints( area, count ), count, powered ) );
		await GameTask.MainThread();
		if ( !_volume.IsValid() || powered != _isPowered ) return;
		var old = _volume.IrradianceTexture;
		_volume.IrradianceTexture = Volume( count.x * LightTile, count.y * LightTile, count.z, ImageFormat.RGBA16161616F, light );
		// It only looks at its pictures when it starts
		_volume.Enabled = false;
		_volume.Enabled = true;
		_volumes.Remove( old );
		old?.Dispose();
	}

	/// <summary>
	/// The game multiplies pictures with light the way both are on a screen. The engine does it with real amounts of
	/// light, and gets the same result when the light is turned into those as well.
	/// </summary>
	internal static float Linear( float value ) => MathF.Pow( MathF.Max( 0, value ), 2.2f );

	internal static void Put( byte[] data, int at, float value )
	{
		ushort bits = BitConverter.HalfToUInt16Bits( (Half)value );
		(data[at], data[at + 1]) = ((byte)bits, (byte)(bits >> 8));
	}

	public Material For( MaterialCache materials, ZoneMaterial source, int sheet )
	{
		if ( _textures.Length == 0 && _dark is not null )
			_textures = _walls.Select( ( x, i ) => x is null ? null : Texture.Create( x.Width, x.Height, ImageFormat.RGBA16161616F ).WithName( $"waw_light_{i}" ).WithData<byte>( _dark[i] ).Finish() ).ToArray();
		if ( sheet < 0 || sheet >= _textures.Length || _textures[sheet] is not { } light ) return materials.Get( source );
		if ( !_materials.TryGetValue( (source, sheet), out var material ) ) _materials[(source, sheet)] = material = materials.CreateLit( source, light, $"{source.Name}_lit{sheet}" );
		return material;
	}

	/// <summary>Light for everything that isn't a wall. The engine keeps it as small maps of all directions, one for each point.</summary>
	public void PutUpGrid( Func<string, Transform, GameObject> child )
	{
		if ( _grid is null ) return;
		var (x, y, z) = (_grid.Reach( 0 ), _grid.Reach( 1 ), _grid.Reach( 2 ));
		var area = new BBox( Vector3.Max( _area.Mins, new Vector3( x.From, y.From, z.From ) ), Vector3.Min( _area.Maxs, new Vector3( x.To, y.To, z.To ) ) );
		if ( area.Size.x <= 0 || area.Size.y <= 0 || area.Size.z <= 0 ) return;
		var volume = child( "Light Grid", global::Transform.Zero ).AddComponent<IndirectLightVolume>( false );
		volume.Bounds = area;
		int density = Density;
		volume.ProbeDensity = density;
		while ( density > 1 && (long)volume.ProbeCounts.x * volume.ProbeCounts.y * volume.ProbeCounts.z > MostPoints ) volume.ProbeDensity = --density;
		var count = volume.ProbeCounts;

		var points = ReadPoints( area, count );
		var light = Shine( points, count, false );
		var distance = new byte[count.x * count.y * count.z * DistanceTile * DistanceTile / 2];
		var known = new byte[points.Length * 8];
		for ( int i = 0; i < points.Length; i++ ) if ( points[i] is not null ) Put( known, i * 8 + 6, 1 );
		// Nothing is in the way of any of them, as the map's points already know about its walls
		// It's red all over, which takes eight times less room in blocks
		for ( int i = 0; i < distance.Length; i += 8 ) (distance[i + 1], distance[i + 3]) = (0xF8, 0xF8);

		volume.IrradianceTexture = Volume( count.x * LightTile, count.y * LightTile, count.z, ImageFormat.RGBA16161616F, light );
		volume.DistanceTexture = Volume( count.x * DistanceTile, count.y * DistanceTile, count.z, ImageFormat.DXT1, distance );
		volume.RelocationTexture = Volume( count.x, count.y, count.z, ImageFormat.RGBA16161616F, known );
		volume.BakeVersion = 1;
		volume.BlendDistance = Beyond;
		volume.Enabled = true;
		_volume = volume;
	}

	Point[] ReadPoints( BBox area, Vector3Int count )
	{
		var step = area.Size / new Vector3( Math.Max( 1, count.x - 1 ), Math.Max( 1, count.y - 1 ), Math.Max( 1, count.z - 1 ) );
		var points = new Point[count.x * count.y * count.z];
		Sandbox.Utility.Parallel.For( 0, points.Length, i =>
		{
			var hull = new float[ZoneGrid.Sides * 3];
			var lamps = new (byte Lamp, float Share)[8];
			var at = area.Mins + step * new Vector3( i % count.x, i / count.x % count.y, i / count.x / count.y );
			if ( _grid.Gather( at.x, at.y, at.z, hull, lamps ) > 0 )
				points[i] = new( hull, at, lamps.Where( x => x.Share > 0 && x.Lamp > 0 && !_lamps.IsSun( x.Lamp ) ).GroupBy( x => x.Lamp ).Select( x => (x.Key, x.Sum( y => y.Share )) ).ToArray() );
		} );
		FillGaps( points, count );
		return points;
	}

	/// <summary>What each point gives off to all sides.</summary>
	byte[] Shine( Point[] points, Vector3Int count, bool powered )
	{
		var ways = new Vector3[LightTile * LightTile];
		// The engine looks the other way
		for ( int i = 0; i < ways.Length; i++ ) ways[i] = -Unfold( new Vector2( i % LightTile + 0.5f, i / LightTile + 0.5f ) / LightTile );
		var light = new byte[points.Length * LightTile * LightTile * 8];
		Sandbox.Utility.Parallel.For( 0, count.y * count.z, row =>
		{
			int py = row % count.y, pz = row / count.y;
			for ( int px = 0; px < count.x; px++ )
			{
				if ( points[row * count.x + px] is not { } point ) continue;
				for ( int i = 0; i < ways.Length; i++ )
				{
					var lamps = Vector3.Zero;
					foreach ( var (lamp, share) in point.Lamps ) lamps += _lamps.ColorOf( lamp, powered ) * (_lamps.Shine( lamp, point.At, ways[i] ) * share);
					int to = ((pz * count.y + py) * LightTile + i / LightTile) * count.x * LightTile + px * LightTile + i % LightTile;
					for ( int k = 0; k < 3; k++ ) Put( light, to * 8 + k * 2, Linear( ZoneGrid.Shine( point.Hull, k, ways[i].x, ways[i].y, ways[i].z ) / 255 * GridPower + lamps[k] ) );
					Put( light, to * 8 + 6, 1 );
				}
			}
		} );
		return light;
	}

	/// <summary>
	/// Where nothing is known all around, things would be black, so the closest known light goes there. Single points inside
	/// of walls stay out of it, or light would come through.
	/// </summary>
	static void FillGaps( Point[] points, Vector3Int count )
	{
		int At( int x, int y, int z ) => (z * count.y + y) * count.x + x;
		var gaps = new HashSet<int>();
		for ( int z = 0; z + 1 < count.z; z++ )
			for ( int y = 0; y + 1 < count.y; y++ )
				for ( int x = 0; x + 1 < count.x; x++ )
				{
					bool known = false;
					for ( int i = 0; i < 8 && !known; i++ ) known = points[At( x + (i & 1), y + (i >> 1 & 1), z + (i >> 2) )] is not null;
					if ( known ) continue;
					for ( int i = 0; i < 8; i++ ) gaps.Add( At( x + (i & 1), y + (i >> 1 & 1), z + (i >> 2) ) );
				}

		var near = points.ToArray();
		var next = new Queue<int>( Enumerable.Range( 0, points.Length ).Where( x => points[x] is not null ) );
		while ( next.TryDequeue( out var from ) )
		{
			int x = from % count.x, y = from / count.x % count.y, z = from / count.x / count.y;
			foreach ( var (dx, dy, dz) in new[] { (0, 0, 1), (0, 0, -1), (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0) } )
			{
				if ( x + dx < 0 || x + dx >= count.x || y + dy < 0 || y + dy >= count.y || z + dz < 0 || z + dz >= count.z ) continue;
				int to = At( x + dx, y + dy, z + dz );
				if ( near[to] is not null ) continue;
				near[to] = near[from];
				next.Enqueue( to );
			}
		}
		foreach ( var gap in gaps ) points[gap] = near[gap];
	}

	Texture Volume( int width, int height, int depth, ImageFormat format, byte[] data )
	{
		var texture = Texture.CreateVolume( width, height, depth, format ).WithData( data ).Finish();
		_volumes.Add( texture );
		return texture;
	}

	/// <summary>The direction that belongs to a place on a square that's folded around a ball.</summary>
	static Vector3 Unfold( Vector2 at )
	{
		at = at * 2 - Vector2.One;
		float z = 1 - MathF.Abs( at.x ) - MathF.Abs( at.y );
		if ( z < 0 ) at = new( (1 - MathF.Abs( at.y )) * (at.x >= 0 ? 1 : -1), (1 - MathF.Abs( at.x )) * (at.y >= 0 ? 1 : -1) );
		return new Vector3( at.x, at.y, z ).Normal;
	}

	/// <summary>Where there should be points, from where zombies walk.</summary>
	public static BBox AreaOf( BBox walked ) => new( walked.Mins - Vector3.Up * Below, walked.Maxs + Vector3.Up * Above );
}
