using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>
/// The light of a map as its makers left it. Walls have it painted on, and everything that moves gets it from a grid of
/// points. The sun, the lamps and the fog are the engine's own, with the map's numbers.
/// </summary>
sealed class MapLight
{
	/// <summary>The game's light is much brighter than white, and this brings it back at that many of its camera's stops.</summary>
	const float UsualExposure = 0.12f, UsualStops = 4.75f;
	/// <summary>Points for every 1024 units. The map has more, but these are close enough to see no difference.</summary>
	const int Density = 11;
	/// <summary>Bigger maps have them further apart, or they'd take too much memory.</summary>
	const int MostPoints = 150000;
	const int LightTile = 8, DistanceTile = 16;
	/// <summary>How far above and below where zombies walk there are points.</summary>
	const float Above = 420, Below = 90, EyeLevel = 60;
	/// <summary>How far outside of the points things are lit like at the edge.</summary>
	const float Beyond = 20000;
	/// <summary>How far past the edge of a triangle it still counts, in pixels.</summary>
	const float Margin = 0.75f;
	/// <summary>How much of the light from one side is on what has no known direction.</summary>
	const float Unknown = 0.8f;
	/// <summary>The game's lamps lose their strength faster than the engine's.</summary>
	const float LampPower = 0.35f;
	/// <summary>Fog ends this many times as far away as where half of everything can't be seen.</summary>
	const float FogEnd = 3;

	sealed record Sheet( int Width, int Height, byte[] Data );

	ZoneLight _light;
	ZoneLamp[] _lamps;
	Sheet[] _pages = [];
	Texture[] _textures = [];
	BBox _area;
	float _exposure = UsualExposure;
	readonly Dictionary<(ZoneMaterial, int), Material> _materials = [];
	readonly List<Texture> _volumes = [];

	/// <summary>Give back its room on the graphics card.</summary>
	public void Clear()
	{
		foreach ( var texture in _textures.Concat( _volumes ) ) texture?.Dispose();
		_textures = [];
		_volumes.Clear();
		_materials.Clear();
	}

	/// <summary>Whether a part of the level has its light painted on it.</summary>
	public bool Has( ZoneWorldSurface surface ) => surface.Sheet < _light.Sheets.Length && surface.Material.TechniqueSet.Contains( "lit_sm" );

	/// <summary>Safe on any thread, and slow.</summary>
	/// <param name="walked">Places all over the part that's played on.</param>
	public static MapLight Read( ZoneAssets assets, BBox area, Vector3[] walked )
	{
		if ( assets.World.Light is not { } source ) return null;
		// The game's camera changes from room to room, but here all of a map is as bright as where most of the playing is done
		float exposure = walked.Length == 0 ? UsualExposure : UsualExposure * MathF.Pow( 2, UsualStops - walked.Average( x => source.StopsAt( x.x, x.y, x.z + EyeLevel ) ) );
		return new() { _exposure = exposure, _light = source, _lamps = assets.Lamps.Where( x => area.Grow( x.Radius ).Contains( ToVector( x.Origin ) ) ).ToArray(), _area = area, _pages = source.Sheets.Select( x => (Sheet)null ).ToArray() };
	}

	/// <summary>Work out how bright each spot of the walls is. Part of that depends on which way they face.</summary>
	public void Paint( GameMount game, IEnumerable<(ModelPiece Piece, int Sheet)> pieces )
	{
		foreach ( var group in pieces.GroupBy( x => x.Sheet ) )
		{
			if ( _light.Sheets[group.Key] is not { } image || game.ReadImage( image ) is not { } pixels ) continue;
			int width = pixels.Width, height = pixels.Height / 3;
			var source = TextureDecoder.ToRgba( pixels );
			var facing = new Vector3[width * height];
			Sandbox.Utility.Parallel.ForEach( group, x => Trace( x.Piece, facing, width, height ) );

			var data = new byte[width * height * 8];
			Sandbox.Utility.Parallel.For( 0, height, y =>
			{
				for ( int i = y * width; i < (y + 1) * width; i++ )
				{
					int a = i * 4, b = a + width * height * 4, c = b + width * height * 4;
					var side = new Vector3( source[c], source[c + 1], source[c + 2] ) / 127.5f - Vector3.One;
					float share = facing[i] == Vector3.Zero ? Unknown : MathF.Max( 0, Vector3.Dot( side, facing[i].Normal ) );
					for ( int k = 0; k < 3; k++ )
						Put( data, i * 8 + k * 2, (source[a + k] / (source[a + 3] + 0.001f) + source[b + k] / (source[b + 3] + 0.001f) * share) * _exposure );
					Put( data, i * 8 + 6, 1 );
				}
			} );
			_pages[group.Key] = new( width, height, data );
		}
	}

	static void Put( byte[] data, int at, float value )
	{
		ushort bits = BitConverter.HalfToUInt16Bits( (Half)Math.Clamp( value, 0, 60 ) );
		(data[at], data[at + 1]) = ((byte)bits, (byte)(bits >> 8));
	}

	/// <summary>Note which way each spot of the picture faces.</summary>
	static void Trace( ModelPiece piece, Vector3[] facing, int width, int height )
	{
		var scale = new Vector2( width, height );
		for ( int i = 0; i < piece.Indices.Length; i += 3 )
		{
			int ia = piece.Indices[i], ib = piece.Indices[i + 1], ic = piece.Indices[i + 2];
			Vector2 a = piece.Sheet[ia] * scale, b = piece.Sheet[ib] * scale, c = piece.Sheet[ic] * scale;
			float size = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
			if ( MathF.Abs( size ) < 0.0001f ) continue;
			// How much a share changes over a pixel, for the margin
			float slack = -Margin * MathF.Max( (b - a).Length, MathF.Max( (c - a).Length, (c - b).Length ) ) / MathF.Abs( size );
			int left = Math.Max( 0, (int)(MathF.Min( a.x, MathF.Min( b.x, c.x ) ) - 1) ), right = Math.Min( width - 1, (int)(MathF.Max( a.x, MathF.Max( b.x, c.x ) ) + 1) );
			int top = Math.Max( 0, (int)(MathF.Min( a.y, MathF.Min( b.y, c.y ) ) - 1) ), bottom = Math.Min( height - 1, (int)(MathF.Max( a.y, MathF.Max( b.y, c.y ) ) + 1) );
			for ( int y = top; y <= bottom; y++ )
				for ( int x = left; x <= right; x++ )
				{
					float px = x + 0.5f, py = y + 0.5f;
					float wb = ((px - a.x) * (c.y - a.y) - (c.x - a.x) * (py - a.y)) / size, wc = ((b.x - a.x) * (py - a.y) - (px - a.x) * (b.y - a.y)) / size, wa = 1 - wb - wc;
					if ( wa < slack || wb < slack || wc < slack ) continue;
					// The middle of a triangle knows better than the edge of the next
					if ( facing[y * width + x] != Vector3.Zero && (wa < 0 || wb < 0 || wc < 0) ) continue;
					facing[y * width + x] = piece.Vertices[ia].Normal * wa + piece.Vertices[ib].Normal * wb + piece.Vertices[ic].Normal * wc;
				}
		}
	}

	public Material For( MaterialCache materials, ZoneMaterial source, int sheet )
	{
		if ( _textures.Length == 0 && _pages.Length > 0 ) _textures = _pages.Select( ( x, i ) => x is null ? null : Texture.Create( x.Width, x.Height, ImageFormat.RGBA16161616F ).WithName( $"bo2_light_{i}" ).WithData<byte>( x.Data ).Finish() ).ToArray();
		_pages = [];
		if ( sheet < 0 || sheet >= _textures.Length || _textures[sheet] is not { } light ) return materials.Get( source );
		if ( !_materials.TryGetValue( (source, sheet), out var material ) ) _materials[(source, sheet)] = material = materials.CreateLit( source, light, $"{source.Name}_lit{sheet}" );
		return material;
	}

	/// <summary>Put up the lights in place of those the scene started with.</summary>
	/// <param name="child">Makes an object at a place.</param>
	public void PutUp( Scene scene, GameObject world, Func<string, Transform, GameObject> child )
	{
		if ( scene.GetAllComponents<DirectionalLight>().FirstOrDefault( x => x.GameObject.Root == world.Root ) is { } sun )
		{
			sun.WorldRotation = Rotation.LookAt( -ToVector( _light.ToSun ) );
			sun.LightColor = ToColor( _light.SunColor );
		}
		// The sky would shine on everything too, even indoors
		foreach ( var sky in scene.GetAllComponents<SkyBox2D>().Where( x => x.GameObject.Root == world.Root ) ) sky.SkyIndirectLighting = false;
		foreach ( var lamp in _lamps )
		{
			var spot = child( "Lamp", new Transform( ToVector( lamp.Origin ), Rotation.LookAt( -ToVector( lamp.ToLight ) ) ) ).AddComponent<SpotLight>();
			spot.LightColor = ToColor( lamp.Color ) * LampPower;
			spot.Radius = lamp.Radius;
			spot.ConeOuter = MathF.Acos( lamp.CosOuter ).RadianToDegree();
			spot.ConeInner = MathF.Acos( lamp.CosInner ).RadianToDegree();
			spot.Shadows = true;
		}
		var air = child( "Fog", global::Transform.Zero );
		air.AddComponent<GradientFog>();
		air.AddComponent<MapFog>().Light = this;
		PutUpGrid( child );
	}

	/// <summary>The air around a place, as the engine has it: its color, where it starts and ends, how high up it goes and from where.</summary>
	public AirLook AirAt( Vector3 at, uint bank )
	{
		var fog = _light.FogAt( at.x, at.y, at.z, bank );
		bool clear = fog.Cover <= 0 || fog.Half <= 0;
		// The game's camera shuts out some of the light where there's a lot. Walls don't get darker with it here, so the fog only does by half
		float shut = MathF.Min( 1, MathF.Sqrt( UsualExposure * MathF.Pow( 2, UsualStops - _light.StopsAt( at.x, at.y, at.z ) ) / _exposure ) );
		var color = ToColor( fog.Color ) * shut;
		return new( color.WithAlpha( clear ? 0 : fog.Cover ), fog.Start, fog.Start + (clear ? Beyond : fog.Half * FogEnd), fog.HalfHeight * FogEnd, fog.Base );
	}

	public const float AirCurve = 0.8f;

	/// <summary>Light for everything that isn't a wall. The engine keeps it as small maps of all directions, one for each point.</summary>
	void PutUpGrid( Func<string, Transform, GameObject> child )
	{
		var (x, y, z) = (_light.Reach( 0 ), _light.Reach( 1 ), _light.Reach( 2 ));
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
			var hull = new float[27];
			var at = area.Mins + step * new Vector3( i % count.x, i / count.x % count.y, i / count.x / count.y );
			if ( _light.Gather( at.x, at.y, at.z, hull ) > 0 ) hulls[i] = hull;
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
					for ( int k = 0; k < 3; k++ ) Put( light, to * 8 + k * 2, ZoneLight.Shine( hull, k, ways[i].x, ways[i].y, ways[i].z ) * _exposure );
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

	static Vector3 ToVector( float[] v ) => new( v[0], v[1], v[2] );
	Color ToColor( float[] v ) => new( v[0] * _exposure, v[1] * _exposure, v[2] * _exposure );
}
