using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>The light that the makers of a map painted on its walls, and what that means for everything in between.</summary>
sealed class MapLight
{
	/// <summary>What the game's shader makes of the first of its three pictures of light, for a wall without bumps.</summary>
	public const float Power = 1.45f;
	/// <summary>The number of a picture with single colours, for what has light in its corners instead of on a sheet.</summary>
	public const int Palette = -1;
	const int PaletteSteps = 32;

	/// <summary>Probes for every 1024 units, and how many there may be.</summary>
	const int Density = 11, MostPoints = 90000;
	const int LightTile = 8, DistanceTile = 16;
	/// <summary>How far outside of the probes things are lit like at the edge.</summary>
	const float Beyond = 20000;
	/// <summary>How far apart to look at the light on walls, and how far in front of them it counts.</summary>
	const float SampleStep = 48, SampleLift = 30;
	const int MostSpread = 40;
	/// <summary>How much of the sun reaches things on average, as it only comes from one side.</summary>
	const float SunOnThings = 0.5f;

	/// <summary>Ready for the graphics card.</summary>
	readonly byte[][] _sheets;
	readonly Texture[] _textures;
	Texture _palette;
	readonly List<Texture> _volumes = [];
	readonly Dictionary<(string, int, int), Material> _materials = [];

	MapLight( byte[][] sheets ) => (_sheets, _textures) = (sheets, new Texture[sheets.Length]);

	/// <summary>Give back its room on the graphics card.</summary>
	public void Clear()
	{
		foreach ( var texture in _textures.Concat( _volumes ).Append( _palette ) ) texture?.Dispose();
		_volumes.Clear();
		_materials.Clear();
	}

	/// <summary>Where a colour is in the picture of all of them.</summary>
	public static (float U, float V) PlaceOf( float r, float g, float b )
	{
		int step( float x ) => Math.Clamp( (int)(x / 256 * PaletteSteps), 0, PaletteSteps - 1 );
		return ((step( r ) + step( g ) * PaletteSteps + 0.5f) / (PaletteSteps * PaletteSteps), (step( b ) + 0.5f) / PaletteSteps);
	}

	static Half[] _linear => _table ??= Enumerable.Range( 0, 256 ).Select( x => (Half)Places.Linear( x / 255f ) ).ToArray();

	static Half[] _table;

	static byte[] Unpack( int count, Func<int, int, byte> read )
	{
		var (data, linear) = (new byte[count * 8], _linear);
		for ( int i = 0; i < count; i++ )
			for ( int c = 0; c < 4; c++ )
			{
				ushort bits = BitConverter.HalfToUInt16Bits( c == 3 ? (Half)1 : linear[read( i, c )] );
				(data[i * 8 + c * 2], data[i * 8 + c * 2 + 1]) = ((byte)bits, (byte)(bits >> 8));
			}
		return data;
	}

	Texture SheetOf( int sheet )
	{
		if ( sheet == Palette ) return _palette ??= Texture.Create( PaletteSteps * PaletteSteps, PaletteSteps, ImageFormat.RGBA16161616F ).WithName( "cod2_colors" )
			.WithData( Unpack( PaletteSteps * PaletteSteps * PaletteSteps, ( i, c ) => (byte)((i / (c switch { 0 => 1, 1 => PaletteSteps, _ => PaletteSteps * PaletteSteps }) % PaletteSteps + 0.5f) * 256 / PaletteSteps) ) ).Finish();
		if ( _textures[sheet] is { } known ) return known;
		return _textures[sheet] = Texture.Create( WallLight.Size, WallLight.Size, ImageFormat.RGBA16161616F ).WithName( $"cod2_light_{sheet}" ).WithData( _sheets[sheet] ).Finish();
	}

	/// <param name="band">Which strip of something that fades, or -1.</param>
	public Material For( MaterialCache materials, string look, int sheet, int band )
	{
		if ( !_materials.TryGetValue( (look, sheet, band), out var material ) )
			_materials[(look, sheet, band)] = material = materials.CreateLit( look, SheetOf( sheet ), sheet, band < 0 ? 1 : Bands.ShareOf( band ) );
		return material;
	}

	// The light in the air

	/// <summary>What comes from the six sides at each point, and how much is known about that.</summary>
	(Vector3 Light, float Weight)[] _air;
	BBox _area;
	Vector3Int _count;

	static Vector3[] Sides => [Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down];

	/// <summary>Work out the light between the walls. Safe on any thread, and slow.</summary>
	public static MapLight Read( GameWorld world, BBox area, Vector3 usual, MapSun sun )
	{
		var light = new MapLight( WallLight.Paint( world, sun ) ) { _area = area, _sun = sun };
		// The same way as the engine counts its probes
		int density = Density;
		Vector3Int count( int of ) => new( Math.Max( 2, (int)MathF.Ceiling( area.Size.x / 1024 * of ) ), Math.Max( 2, (int)MathF.Ceiling( area.Size.y / 1024 * of ) ), Math.Max( 2, (int)MathF.Ceiling( area.Size.z / 1024 * of ) ) );
		while ( density > 1 && (long)count( density ).x * count( density ).y * count( density ).z > MostPoints ) density--;
		light._density = density;
		var probe = light._count = count( density );
		var step = light._step = area.Size / new Vector3( probe.x - 1, probe.y - 1, probe.z - 1 );
		var air = light._air = new (Vector3, float)[probe.x * probe.y * probe.z * 6];
		var sides = Sides;
		var sunny = light._sunny = new (float Share, float Weight)[air.Length / 6];

		foreach ( var surface in world.Surfaces )
		{
			if ( surface.Sheet < 0 || surface.Sheet >= world.Sheets.Length ) continue;
			var sheet = world.Sheets[surface.Sheet];
			for ( int i = 0; i + 2 < surface.Indices.Length; i += 3 )
			{
				var (a, b, c) = (world.Vertices[surface.Indices[i]], world.Vertices[surface.Indices[i + 1]], world.Vertices[surface.Indices[i + 2]]);
				var (pa, pb, pc) = (a.Position.ToVector(), b.Position.ToVector(), c.Position.ToVector());
				int steps = Math.Clamp( (int)(MathF.Max( pa.Distance( pb ), pa.Distance( pc ) ) / SampleStep) + 1, 1, 40 );
				float share = Vector3.Cross( pb - pa, pc - pa ).Length / (steps * (steps + 1));
				var normal = a.Normal.ToVector();
				for ( int row = 0; row < steps; row++ )
					for ( int column = 0; column < steps - row; column++ )
					{
						float u = (row + 0.33f) / steps, v = (column + 0.33f) / steps, w = 1 - u - v;
						var at = (pa * w + pb * u + pc * v + normal * SampleLift - area.Mins) / step;
						int x = (int)MathF.Round( at.x ), y = (int)MathF.Round( at.y ), z = (int)MathF.Round( at.z );
						if ( x < 0 || y < 0 || z < 0 || x >= probe.x || y >= probe.y || z >= probe.z ) continue;
						var (color, open) = WallLight.Look( sheet, a.LightU * w + b.LightU * u + c.LightU * v, a.LightV * w + b.LightV * u + c.LightV * v );
						int cell = ((z * probe.y + y) * probe.x + x) * 6;
						if ( Vector3.Dot( normal, sun.Way ) > 0.1f ) sunny[cell / 6] = (sunny[cell / 6].Share + open * share, sunny[cell / 6].Weight + share);
						for ( int side = 0; side < 6; side++ )
							if ( Vector3.Dot( normal, sides[side] ) is > 0.05f and var facing ) air[cell + side] = (air[cell + side].Light + color * facing * share, air[cell + side].Weight + facing * share);
					}
			}
		}
		light.Spread( usual );
		return light;
	}

	int _density;
	Vector3 _step;
	MapSun _sun;
	/// <summary>How much sun there is on the walls around each point.</summary>
	(float Share, float Weight)[] _sunny;

	/// <summary>Where nothing is known, it's like close by.</summary>
	void Spread( Vector3 usual )
	{
		for ( int i = 0; i < _air.Length; i++ ) if ( _air[i].Weight > 0 ) _air[i] = (_air[i].Light / _air[i].Weight, 1);
		int[] ways = [1, -1, _count.x, -_count.x, _count.x * _count.y, -_count.x * _count.y];
		for ( int turn = 0; turn < MostSpread; turn++ )
		{
			var next = new (Vector3 Light, float Weight)[_air.Length];
			bool changed = false;
			for ( int i = 0; i < _air.Length; i++ )
			{
				next[i] = _air[i];
				if ( _air[i].Weight > 0 ) continue;
				var (sum, weight) = (Vector3.Zero, 0f);
				foreach ( int way in ways )
					if ( i + way * 6 is >= 0 and var other && other < _air.Length && _air[other].Weight > 0 ) (sum, weight) = (sum + _air[other].Light, weight + 1);
				if ( weight == 0 ) continue;
				next[i] = (sum / weight, 1);
				changed = true;
			}
			_air = next;
			if ( !changed ) break;
		}
		for ( int i = 0; i < _air.Length; i++ ) if ( _air[i].Weight == 0 ) _air[i] = (usual, 1);
	}

	/// <summary>Light for everything that isn't a wall. The engine keeps it as small maps of all directions, one for each point.</summary>
	public void PutUp( Func<string, Transform, GameObject> child )
	{
		var volume = child( "Light", global::Transform.Zero ).AddComponent<IndirectLightVolume>( false );
		volume.Bounds = _area;
		volume.ProbeDensity = _density;
		var count = volume.ProbeCounts;
		var step = _area.Size / new Vector3( Math.Max( 1, count.x - 1 ), Math.Max( 1, count.y - 1 ), Math.Max( 1, count.z - 1 ) );
		var ways = new Vector3[LightTile * LightTile];
		// The engine looks the other way
		for ( int i = 0; i < ways.Length; i++ ) ways[i] = -Unfold( new Vector2( i % LightTile + 0.5f, i / LightTile + 0.5f ) / LightTile );
		var light = new byte[count.x * count.y * count.z * LightTile * LightTile * 8];
		Sandbox.Utility.Parallel.For( 0, count.y * count.z, row =>
		{
			int py = row % count.y, pz = row / count.y;
			var cube = new Vector3[6];
			for ( int px = 0; px < count.x; px++ )
			{
				int cell = CellAt( new Vector3( px, py, pz ) * step );
				for ( int side = 0; side < 6; side++ ) cube[side] = _air[cell + side].Light;
				for ( int i = 0; i < ways.Length; i++ )
				{
					var color = Shine( cube, ways[i] );
					int to = (((pz * count.y + py) * LightTile + i / LightTile) * count.x * LightTile + px * LightTile + i % LightTile) * 8;
					for ( int c = 0; c < 3; c++ ) Put( light, to + c * 2, Places.Linear( color[c] * Power ) );
					Put( light, to + 6, 1 );
				}
			}
		} );
		var distance = new byte[count.x * count.y * count.z * DistanceTile * DistanceTile / 2];
		// It's red all over, which takes eight times less room in blocks: nothing is in the way
		for ( int i = 0; i < distance.Length; i += 8 ) (distance[i + 1], distance[i + 3]) = (0xF8, 0xF8);
		var known = new byte[count.x * count.y * count.z * 8];
		for ( int i = 0; i < known.Length; i += 8 ) Put( known, i + 6, 1 );
		volume.IrradianceTexture = Volume( count.x * LightTile, count.y * LightTile, count.z, ImageFormat.RGBA16161616F, light );
		volume.DistanceTexture = Volume( count.x * DistanceTile, count.y * DistanceTile, count.z, ImageFormat.DXT1, distance );
		volume.RelocationTexture = Volume( count.x, count.y, count.z, ImageFormat.RGBA16161616F, known );
		volume.BakeVersion = 1;
		volume.BlendDistance = Beyond;
		volume.Enabled = true;
	}

	/// <param name="from">From the corner of the area.</param>
	int CellAt( Vector3 from )
	{
		var at = from / _step;
		int x = Math.Clamp( (int)MathF.Round( at.x ), 0, _count.x - 1 ), y = Math.Clamp( (int)MathF.Round( at.y ), 0, _count.y - 1 ), z = Math.Clamp( (int)MathF.Round( at.z ), 0, _count.z - 1 );
		return ((z * _count.y + y) * _count.x + x) * 6;
	}

	static Vector3 Shine( Vector3[] cube, Vector3 way ) => cube[way.x > 0 ? 0 : 1] * way.x * way.x + cube[way.y > 0 ? 2 : 3] * way.y * way.y + cube[way.z > 0 ? 4 : 5] * way.z * way.z;

	/// <summary>How the light is at a spot, for what the engine doesn't light, such as the gun in hand and smoke.</summary>
	public Color At( Vector3 spot )
	{
		int cell = CellAt( spot - _area.Mins );
		var sum = Vector3.Zero;
		for ( int side = 0; side < 6; side++ ) sum += _air[cell + side].Light / 6;
		if ( _sunny[cell / 6] is { Weight: > 0 } sunny ) sum += _sun.Color * (sunny.Share / sunny.Weight * SunOnThings / Power);
		return new( Places.Linear( sum.x * Power ), Places.Linear( sum.y * Power ), Places.Linear( sum.z * Power ) );
	}

	public static void Put( byte[] data, int at, float value )
	{
		ushort bits = BitConverter.HalfToUInt16Bits( (Half)value );
		(data[at], data[at + 1]) = ((byte)bits, (byte)(bits >> 8));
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
}
