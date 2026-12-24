using WorldAtWar.Formats;

namespace WorldAtWar;

/// <summary>The light that the makers of a map painted on its walls.</summary>
sealed class MapLight
{
	/// <summary>How much brighter than in its files a map is here.</summary>
	const float Exposure = 4;
	/// <summary>How much stronger the light on walls is than what the grid says for the same place.</summary>
	const float GridPower = 1.7f;
	/// <summary>Points for every 1024 units. The map has more, but these are close enough to see no difference.</summary>
	const int Density = 11;
	/// <summary>Bigger maps have them further apart, or they'd take too much memory.</summary>
	const int MostPoints = 150000;
	const int LightTile = 8, DistanceTile = 16;
	/// <summary>How far above and below where zombies walk there are points.</summary>
	const float Above = 420, Below = 90;
	/// <summary>How far outside of the points things are lit like at the edge.</summary>
	const float Beyond = 20000;

	sealed record Sheet( int Width, int Height, byte[] Data );

	Sheet[] _pages = [];
	Texture[] _textures = [];
	ZoneGrid _grid;
	BBox _area;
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

	public bool Has( int sheet ) => sheet < _pages.Length && _pages[sheet] is not null;

	/// <summary>Safe on any thread, and slow.</summary>
	/// <param name="walked">Where zombies walk.</param>
	public static MapLight Read( ZoneWorld world, BBox walked ) => new() { _grid = world.Grid, _area = AreaOf( walked ), _pages = world.Sheets.Select( ReadSheet ).ToArray() };

	/// <summary>What the game's shader works out for a flat wall: the plain light, and the share of the light from one side that reaches it.</summary>
	static Sheet ReadSheet( ZoneImage image )
	{
		if ( image?.Embedded is null || Iwi.FromZone( image ) is not { Format: PixelFormat.Rgba8 } pixels ) return null;
		int width = pixels.Width, height = pixels.Height / 2, half = width * height * 4;
		var source = pixels.Data;
		var data = new byte[width * height * 8];
		Sandbox.Utility.Parallel.For( 0, height, y =>
		{
			for ( int at = y * width * 4; at < (y + 1) * width * 4; at += 4 )
			{
				float x = source[at + 3] / 255f * 4.08f - 2.08f, z = source[half + at + 3] / 255f * 4.06451607f - 2.06451607f;
				float share = MathF.Min( 1, 0.4f + 0.6f * MathF.Pow( 2, -(x * x + z * z) ) );
				for ( int k = 0; k < 3; k++ ) Put( data, at * 2 + k * 2, (source[at + k] + source[half + at + k] * share) / 255f * Exposure );
				Put( data, at * 2 + 6, 1 );
			}
		} );
		return new( width, height, data );
	}

	static void Put( byte[] data, int at, float value )
	{
		ushort bits = BitConverter.HalfToUInt16Bits( (Half)value );
		(data[at], data[at + 1]) = ((byte)bits, (byte)(bits >> 8));
	}

	public Material For( MaterialCache materials, ZoneMaterial source, int sheet )
	{
		if ( _textures.Length == 0 && _pages.Length > 0 )
		{
			_textures = _pages.Select( ( x, i ) => x is null ? null : Texture.Create( x.Width, x.Height, ImageFormat.RGBA16161616F ).WithName( $"waw_light_{i}" ).WithData<byte>( x.Data ).Finish() ).ToArray();
			_pages = [];
		}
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

		var light = new byte[count.x * count.y * count.z * LightTile * LightTile * 8];
		var distance = new byte[count.x * count.y * count.z * DistanceTile * DistanceTile / 2];
		var known = new byte[count.x * count.y * count.z * 8];
		var step = area.Size / new Vector3( Math.Max( 1, count.x - 1 ), Math.Max( 1, count.y - 1 ), Math.Max( 1, count.z - 1 ) );
		var ways = new Vector3[LightTile * LightTile];
		// The engine looks the other way
		for ( int i = 0; i < ways.Length; i++ ) ways[i] = -Unfold( new Vector2( i % LightTile + 0.5f, i / LightTile + 0.5f ) / LightTile );
		var hulls = new float[count.x * count.y * count.z][];
		Sandbox.Utility.Parallel.For( 0, hulls.Length, i =>
		{
			var hull = new float[ZoneGrid.Sides * 3];
			var at = area.Mins + step * new Vector3( i % count.x, i / count.x % count.y, i / count.x / count.y );
			if ( _grid.Gather( at.x, at.y, at.z, hull ) > 0 ) hulls[i] = hull;
		} );
		FillGaps( hulls, count );
		Sandbox.Utility.Parallel.For( 0, count.y * count.z, row =>
		{
			int py = row % count.y, pz = row / count.y;
			for ( int px = 0; px < count.x; px++ )
			{
				if ( hulls[row * count.x + px] is not { } hull ) continue;
				Put( known, (row * count.x + px) * 8 + 6, 1 );
				for ( int i = 0; i < ways.Length; i++ )
				{
					int to = ((pz * count.y + py) * LightTile + i / LightTile) * count.x * LightTile + px * LightTile + i % LightTile;
					for ( int k = 0; k < 3; k++ ) Put( light, to * 8 + k * 2, ZoneGrid.Shine( hull, k, ways[i].x, ways[i].y, ways[i].z ) / 255 * GridPower * Exposure );
					Put( light, to * 8 + 6, 1 );
				}
			}
		} );
		// Nothing is in the way of any of them, as the map's points already know about its walls
		// It's red all over, which takes eight times less room in blocks
		for ( int i = 0; i < distance.Length; i += 8 ) (distance[i + 1], distance[i + 3]) = (0xF8, 0xF8);

		volume.IrradianceTexture = Volume( count.x * LightTile, count.y * LightTile, count.z, ImageFormat.RGBA16161616F, light );
		volume.DistanceTexture = Volume( count.x * DistanceTile, count.y * DistanceTile, count.z, ImageFormat.DXT1, distance );
		volume.RelocationTexture = Volume( count.x, count.y, count.z, ImageFormat.RGBA16161616F, known );
		volume.BakeVersion = 1;
		volume.BlendDistance = Beyond;
		volume.Enabled = true;
	}

	/// <summary>
	/// Where nothing is known all around, things would be black, so the closest known light goes there. Single points inside
	/// of walls stay out of it, or light would come through.
	/// </summary>
	static void FillGaps( float[][] hulls, Vector3Int count )
	{
		int At( int x, int y, int z ) => (z * count.y + y) * count.x + x;
		var gaps = new HashSet<int>();
		for ( int z = 0; z + 1 < count.z; z++ )
			for ( int y = 0; y + 1 < count.y; y++ )
				for ( int x = 0; x + 1 < count.x; x++ )
				{
					bool known = false;
					for ( int i = 0; i < 8 && !known; i++ ) known = hulls[At( x + (i & 1), y + (i >> 1 & 1), z + (i >> 2) )] is not null;
					if ( known ) continue;
					for ( int i = 0; i < 8; i++ ) gaps.Add( At( x + (i & 1), y + (i >> 1 & 1), z + (i >> 2) ) );
				}

		var near = hulls.ToArray();
		var next = new Queue<int>( Enumerable.Range( 0, hulls.Length ).Where( x => hulls[x] is not null ) );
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
		foreach ( var gap in gaps ) hulls[gap] = near[gap];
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
