using BlackOps2.Formats;

namespace BlackOps2;

// What glows on a finish. It lies over the gun as see-through layers, so that each can move by itself:
// embers behind the cracks of a lava, and the three depths of a crystal.
sealed partial class MaterialCache
{
	/// <summary>Where it glows, what the glow looks like, and how hot each part is.</summary>
	const uint GlowPlaces = 0x34D849D5, GlowColor = 0x0758617D, GlowHeat = 0xE4B9BF3B;
	/// <summary>The depths of a crystal: a web on top, sparks in the middle and glows at the bottom.</summary>
	const uint CrystalWeb = 0xDD64512E, CrystalSparks = 0xDD64DD0D, CrystalDepths = 0x59D9FBDC;
	/// <summary>How often a second the brightness of embers changes.</summary>
	const float Flickers = 10;
	/// <summary>How bright a crystal is next to the numbers of the game, which has other exposure.</summary>
	const float CrystalExposure = 0.35f;
	/// <summary>How fast the depths of a crystal drift, in repeats a second. In the game they only shift with where you look from.</summary>
	static Vector2 WebDrift => new( 0.008f, 0.012f );
	static Vector2 SparksDrift => new( -0.03f, 0.02f );
	static Vector2 DepthsDrift => new( 0.05f, -0.03f );

	/// <param name="Key">Names its pictures.</param>
	/// <param name="Color">The light of a point.</param>
	/// <param name="Cover">How much of it shows there.</param>
	/// <param name="Drift">How fast all of it moves.</param>
	/// <param name="Behind">How fast its light moves behind where it shows.</param>
	sealed record Layer( string Key, int Size, Func<int, int, int, float> Color, Func<int, int, float> Cover, float Strength, Vector2 Scale, Vector2 Drift, Vector2 Behind );

	sealed record Flickering( Material Material, float Strength, float Least, float Most );
	readonly List<Flickering> _flickering = [];
	int _flicker;

	static float Setting( ZoneMaterial of, string name, float otherwise ) => of.Settings.TryGetValue( name, out var value ) ? value.X : otherwise;
	static Vector2 Pair( ZoneMaterial of, string name, Vector2 otherwise ) => of.Settings.TryGetValue( name, out var value ) ? new( value.X, value.Y ) : otherwise;
	static bool IsLava( ZoneMaterial finish ) => ImageIn( finish, GlowPlaces ) is not null;
	static bool IsCrystal( ZoneMaterial finish ) => ImageIn( finish, CrystalDepths ) is not null;

	/// <summary>The layers of light on a finish, from the bottom up. None when nothing on it glows.</summary>
	public IReadOnlyList<Material> GetGlow( GunFinish.Look look )
	{
		var to = host.Resolve( look.To );
		if ( to is null || !(IsLava( to ) || IsCrystal( to )) ) return [];
		var name = $"{to.Name}+glow{look.TileX}x{look.TileY}";
		var made = new List<Material>();
		lock ( _lock )
		{
			for ( int i = 0; _materials.TryGetValue( $"{name}/{i}", out var known ); i++ ) made.Add( known );
			if ( made.Count > 0 ) return made;
			foreach ( var layer in Layers( to ) )
			{
				var material = Create( $"{name}/{made.Count}", layer, new Vector2( look.TileX, look.TileY ) );
				if ( IsLava( to ) ) _flickering.Add( new( material, layer.Strength, Setting( to, "Flicker_Min", 1 ), Setting( to, "Flicker_Max", 1 ) ) );
				_materials[$"{name}/{made.Count}"] = material;
				made.Add( material );
			}
		}
		return made;
	}

	Material Create( string name, Layer layer, Vector2 tile )
	{
		var material = Material.Create( $"mount://{host.Ident}/materials/{name}.vmat", "shaders/standard.shader", false );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Set( "g_tColor", Take( $"{layer.Key}#cover", () => CoverOf( layer ), false ) );
		material.Set( "g_tSelfIllumMask", Take( $"{layer.Key}#light", () => LightOf( layer ), false ) );
		material.Set( "g_vTexCoordScale", tile * layer.Scale );
		material.Set( "g_vTexCoordScrollSpeed", layer.Drift );
		material.Set( "g_vSelfIllumScrollSpeed", layer.Behind );
		material.Set( "g_vSelfIllumTint", new Vector3( 1, 1, 1 ) );
		material.Set( "g_flSelfIllumAlbedoFactor", 0f );
		material.Set( "g_flSelfIllumScale", 1f );
		material.Set( "g_flSelfIllumBrightness", MathF.Log2( layer.Strength ) );
		return material;
	}

	void PrepareGlow( ZoneMaterial finish )
	{
		foreach ( var layer in Layers( finish ) )
			foreach ( var (key, make) in new (string, Func<Decoded>)[] { ($"{layer.Key}#cover", () => CoverOf( layer )), ($"{layer.Key}#light", () => LightOf( layer )) } )
			{
				lock ( _lock )
					if ( _textures.ContainsKey( key ) || _decoded.ContainsKey( key ) ) continue;
				_decoded[key] = make();
			}
	}

	/// <summary>Embers get another brightness every so often.</summary>
	public void Flicker( float time )
	{
		int now = (int)(time * Flickers);
		if ( now == _flicker ) return;
		_flicker = now;
		lock ( _lock )
			foreach ( var one in _flickering )
				one.Material.Set( "g_flSelfIllumBrightness", MathF.Log2( one.Strength * Game.Random.Float( one.Least, one.Most ) ) );
	}

	IEnumerable<Layer> Layers( ZoneMaterial of )
	{
		if ( IsLava( of ) )
		{
			var (places, embers, heat) = (TileOf( of, GlowPlaces ), TileOf( of, GlowColor ), TileOf( of, GlowHeat ));
			if ( places is null || embers is null ) yield break;
			int size = places.Width;
			yield return new( $"{of.Name}/embers", size, ( x, y, c ) => embers.At( x, y, size, c ), ( x, y ) => places.At( x, y, size, 0 ) * (heat?.At( x, y, size, 0 ) ?? 1),
				Setting( of, "Ember_Intens", 1 ) * Setting( of, "Heat_Intensi", 1 ), Vector2.One, default, Pair( of, "Ember_Direct", default ) * Setting( of, "Ember_Scale", 1 ) );
			yield break;
		}
		if ( !IsCrystal( of ) ) yield break;
		float strength = MathF.Pow( Setting( of, "Emissive_Amo", 1 ), 2 ) * CrystalExposure;
		if ( TileOf( of, CrystalDepths ) is { } depths )
		{
			float Most( int x, int y ) => MathF.Max( depths.At( x, y, depths.Width, 0 ), MathF.Max( depths.At( x, y, depths.Width, 1 ), depths.At( x, y, depths.Width, 2 ) ) );
			// Its light is squared, half of which its cover does
			yield return new( $"{of.Name}/depths", depths.Width, ( x, y, c ) => MathF.Pow( depths.At( x, y, depths.Width, c ), 2 ) / MathF.Max( Most( x, y ), 0.01f ), Most,
				strength, Pair( of, "Layer3Scale", Vector2.One ), DepthsDrift, default );
		}
		foreach ( var (slot, number, drift) in new[] { (CrystalSparks, 2, SparksDrift), (CrystalWeb, 1, WebDrift) } )
			if ( TileOf( of, slot ) is { } picture )
			{
				float cover = Setting( of, $"Layer{number}Alpha", 1 );
				// The game mixes its layers before it squares them
				yield return new( $"{of.Name}/{number}", picture.Width, ( x, y, c ) => MathF.Pow( picture.At( x, y, picture.Width, c ), 2 ), ( x, y ) => MathF.Pow( Math.Min( picture.At( x, y, picture.Width, 3 ) * cover, 1 ), 2 ),
					strength, Pair( of, $"Layer{number}Scale", Vector2.One ), drift, default );
			}
	}

	/// <summary>Black, as all of its light is its own.</summary>
	static Decoded CoverOf( Layer layer ) => Paint( layer.Size, ( x, y, c ) => c == 3 ? ToByte( layer.Cover( x, y ) ) : (byte)0 );
	static Decoded LightOf( Layer layer ) => Paint( layer.Size, ( x, y, c ) => c == 3 ? (byte)255 : ToScreen( layer.Color( x, y, c ) ) );

	static Decoded Paint( int size, Func<int, int, int, byte> point )
	{
		var data = new byte[size * size * 4];
		for ( int i = 0; i < data.Length; i++ ) data[i] = point( i / 4 % size, i / 4 / size, i % 4 );
		return new( size, size, data );
	}

	/// <summary>A picture's texture, made ahead of time or now.</summary>
	Texture Take( string key, Func<Decoded> make, bool linear )
	{
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( !_decoded.TryRemove( key, out var made ) ) made = make();
		if ( made is not null )
			texture = Texture.Create( made.Width, made.Height, linear ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888 ).WithData<byte>( made.Data ).WithMips().Finish();
		return _textures[key] = texture;
	}
}
