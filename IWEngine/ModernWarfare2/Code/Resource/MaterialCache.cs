using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>Turns the game's materials into s&amp;box ones, sharing them between models.</summary>
/// <param name="folder">Where its materials are said to be. Every map has a cache of its own, so that it can let go of all of it.</param>
sealed class MaterialCache( GameMount host, string folder = "materials" )
{
	// Texture slots are hashes of their shader names. Blended materials have more, for the layers above the first
	static uint[] ColorSlots => [0xA0AB1041];
	static uint[] NormalSlots => [0x59D30D0F];
	/// <summary>The pattern on a gun.</summary>
	const uint DetailSlot = 0xEB529B4D;
	const string CamoStart = "weapon_camo";
	/// <summary>How much of what's around each spot mirrors, and in which colour.</summary>
	const uint ShineSlot = 0x34ECCCB3;
	const int ColorSemantic = 2, NormalSemantic = 5;
	const float LeastLight = 0.08f;

	/// <summary>The sand and the walls of a map mirror nothing in the game, where the engine's would glint towards the sun.</summary>
	readonly byte _rough = (byte)(folder == "materials" ? 191 : 255);

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, Decoded> _decoded = new( StringComparer.OrdinalIgnoreCase );
	readonly object _lock = new();

	/// <summary>A texture that's ready to upload.</summary>
	sealed record Decoded( int Width, int Height, byte[] Data )
	{
		/// <summary>The picture and its smaller versions the way the graphics card wants them, if that takes less room than plain pixels.</summary>
		public byte[][] Levels { get; init; }
		public ImageFormat Format { get; init; }
	}

	/// <param name="cover">How much of it is seen, for what fades.</param>
	public Material Get( ZoneMaterial source, float cover = 1 )
	{
		source = host.Resolve( source );
		var name = $"{source?.Name ?? "missing"}{(cover < 1 ? $"_{cover * 100:0}" : "")}";
		lock ( _lock )
		{
			if ( !_materials.TryGetValue( name, out var material ) ) _materials[name] = material = Create( name, source, cover );
			return material;
		}
	}

	/// <summary>What the bottom layer of a level's material is by itself. Layers are written as "*1n_2n(bottom:top)".</summary>
	public ZoneMaterial BaseOf( ZoneMaterial source )
	{
		if ( source?.Name is not ['*', ..] name || name.IndexOf( '(' ) is not (> 0 and var open) ) return source;
		return host.FindMaterial( name[(open + 1)..].Split( ':', ')' )[0] ) ?? source;
	}

	/// <summary>Decode a material's textures ahead of time. Safe on any thread.</summary>
	public void Prepare( ZoneMaterial source )
	{
		source = host.Resolve( source );
		if ( source is null ) return;
		lock ( _lock )
			if ( _materials.ContainsKey( source.Name ) ) return;
		foreach ( var (image, normal) in new[] { (Pick( source, ColorSemantic, ColorSlots ), false), (Pick( source, NormalSemantic, NormalSlots ), true) } )
		{
			if ( image is null || IsBuiltIn( image.Name ) || _decoded.ContainsKey( Key( image, normal ) ) ) continue;
			lock ( _lock )
				if ( _textures.ContainsKey( Key( image, normal ) ) ) continue;
			if ( !normal && ShineOf( source ) is not null ) continue;
			if ( Pack( image, normal ) is { } decoded ) _decoded[Key( image, normal )] = decoded;
		}
		if ( ShineOf( source ) is { } shine && Pick( source, ColorSemantic, ColorSlots ) is { } color && ShinyKey( source, color ) is var key && !_decoded.ContainsKey( key ) )
		{
			lock ( _lock )
				if ( _textures.ContainsKey( key ) ) return;
			if ( Polish( source, color, shine ) is { } polished ) _decoded[key] = polished;
		}
	}

	/// <summary>Guns and hands get most of their looks from what they mirror, and are almost black without it.</summary>
	static ZoneImage ShineOf( ZoneMaterial source )
	{
		if ( source is null || !source.TechniqueSet.StartsWith( "mc_l" ) || !Shiny.Any( x => source.Name.Contains( x, StringComparison.OrdinalIgnoreCase ) ) ) return null;
		return source.Textures.FirstOrDefault( x => x.Slot == ShineSlot ).Image is { } image && !IsBuiltIn( image.Name ) ? image : null;
	}

	static readonly string[] Shiny = ["weapon", "viewhand", "viewmodel", "attach", "_arm", "glove", "mp_body", "head", "ghillie", "body"];
	static string ShinyKey( ZoneMaterial source, ZoneImage color ) => $"{color.Name}#{source.Name}";

	/// <summary>
	/// The engine has nothing around for things in front of the eyes to mirror, so what they'd mirror becomes a part of their colour.
	/// The game mirrors more at the edges, which here is the share for a slope in between.
	/// </summary>
	Decoded Polish( ZoneMaterial source, ZoneImage color, ZoneImage shine )
	{
		const float Slope = 0.35f, Around = 0.6f, Brightest = 0.85f;
		if ( Decode( color, false ) is not { } plain || Decode( shine, false ) is not { } gloss ) return Pack( color, false );
		var (least, most, power, _) = source.Settings.TryGetValue( "envMapParms", out var own ) ? own : (0.2f, 1, 2.5f, 2);
		float share = (least + (most - least) * MathF.Pow( Slope, MathF.Max( power, 0.1f ) )) * Around;
		var data = plain.Data;
		for ( int y = 0; y < plain.Height; y++ )
			for ( int x = 0; x < plain.Width; x++ )
			{
				int to = (y * plain.Width + x) * 4, from = (y * gloss.Height / plain.Height * gloss.Width + x * gloss.Width / plain.Width) * 4;
				for ( int c = 0; c < 3; c++ )
				{
					float own1 = Linears[data[to + c]];
					data[to + c] = ToScreen( MathF.Max( own1, MathF.Min( own1 + Linears[gloss.Data[from + c]] * share, Brightest ) ) );
				}
			}
		return plain;
	}

	static readonly float[] Linears = Enumerable.Range( 0, 256 ).Select( x => MapLight.Linear( x / 255f ) ).ToArray();
	static readonly byte[] Screens = Enumerable.Range( 0, 4096 ).Select( x => (byte)Math.Clamp( (x / 4095f <= 0.0031308f ? x / 4095f * 12.92f : 1.055f * MathF.Pow( x / 4095f, 1 / 2.4f ) - 0.055f) * 255 + 0.5f, 0, 255 ) ).ToArray();
	static byte ToScreen( float light ) => Screens[(int)(Math.Clamp( light, 0, 1 ) * 4095)];

	Texture LoadPolished( ZoneMaterial source )
	{
		var color = Pick( source, ColorSemantic, ColorSlots );
		if ( color is null || ShineOf( source ) is not { } shine ) return Load( color, false ) ?? LoadStandIn( source, color );
		var key = ShinyKey( source, color );
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( !_decoded.TryRemove( key, out var decoded ) ) decoded = Polish( source, color, shine );
		return _textures[key] = decoded is null ? null : decoded.Levels is null ? Upload( decoded, key ) : Load( color, false );
	}

	/// <summary>
	/// A handful of pictures, like split logs, are packed as wavelets, which nothing here can read. The bumps of the same
	/// surface show its grain, so they are painted in about the right colour.
	/// </summary>
	Texture LoadStandIn( ZoneMaterial source, ZoneImage color )
	{
		if ( color is null || IsBuiltIn( color.Name ) || Pick( source, NormalSemantic, NormalSlots ) is not { } bumps || IsBuiltIn( bumps.Name ) ) return null;
		var key = $"{color.Name}#standin";
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( Decode( bumps, true ) is not { Data: { } data } decoded ) return _textures[key] = null;
		var wanted = color.Name.Contains( "gray" ) ? new Vector3( 118, 112, 104 ) : color.Name.Contains( "dark" ) ? new Vector3( 72, 57, 44 ) : new Vector3( 116, 90, 66 );
		for ( int i = 0; i < data.Length; i += 4 )
		{
			// Dark where it leans away, as if lit from one corner
			float share = Math.Clamp( 1 + (data[i] + data[i + 1] - 256) / 128f, 0.35f, 1.5f );
			for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)Math.Clamp( wanted[c] * share, 0, 255 );
			data[i + 3] = 255;
		}
		return _textures[key] = Upload( decoded, key );
	}

	/// <summary>Let go of everything, or the maps so far would fill the graphics card.</summary>
	public void Empty()
	{
		lock ( _lock )
		{
			_materials.Clear();
			_decoded.Clear();
			foreach ( var texture in _textures.Values ) texture?.Dispose();
			_textures.Clear();
		}
	}

	/// <summary>A material's picture by itself, such as an icon.</summary>
	public async Task<Texture> LoadImageAsync( ZoneMaterial source, string name )
	{
		Decoded decoded = null;
		await GameTask.RunInThreadAsync( () => decoded = PictureOf( source ) );
		await GameTask.MainThread();
		return Upload( decoded, name );
	}

	/// <summary>A material's picture by itself, such as an icon.</summary>
	public Texture LoadImage( ZoneMaterial source, string name ) => Upload( PictureOf( source ), name );

	Decoded PictureOf( ZoneMaterial source )
	{
		source = host.Resolve( source );
		var image = Pick( source, ColorSemantic, ColorSlots ) ?? source?.Textures.Select( x => x.Image ).FirstOrDefault( x => x is not null );
		return image is null ? null : Decode( image, false );
	}

	static Texture Upload( Decoded decoded, string name ) =>
		decoded is null ? null : Texture.Create( decoded.Width, decoded.Height ).WithName( name ).WithData<byte>( decoded.Data ).WithMips().Finish();

	static string Key( ZoneImage image, bool normal ) => normal ? $"{image.Name}#normal" : image.Name;

	Material Create( string name, ZoneMaterial source, float cover )
	{
		var material = Material.Create( $"mount://{GameMount.Id}/{folder}/{name.Replace( '*', '_' ).Replace( ':', '_' )}.vmat", "shaders/standard.shader", false );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );

		// Low bits of the state word: source and destination blend, then "alpha test off"
		uint state = source?.StateBits ?? 0x812;
		uint from = state & 15, to = state >> 4 & 15;
		// Light beams only add as much as there's room for
		bool adds = Adds( source );
		if ( to is 6 or 2 || Darkens( source ) ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( source is not null && state != 0 && ((state & 0x800) == 0 || IsCut( source )) ) material.SetFeature( "F_ALPHA_TEST", 1 );

		if ( cover < 1 ) material.Set( "g_flOpacityScale", cover );
		// The clear front of an eye only has masks, no colour
		bool clear = source?.TechniqueSet.Contains( "eye_cornea" ) == true;
		if ( clear ) material.SetFeature( "F_TRANSLUCENT", 1 );
		// Fog would show all of what's mostly clear
		if ( adds ) material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", clear ? Clear : Darkens( source ) || adds ? LoadStain( Pick( source, ColorSemantic, ColorSlots ), adds ) : LoadPolished( source ) ?? Texture.White );
		if ( IsRedDot( source ) )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_tColor", LoadDot( Pick( source, ColorSemantic, ColorSlots ) ) );
		}
		// The game works out its colour, and the picture is only there to mark it
		if ( IsWater( source ) ) material.Set( "g_tColor", Murk );
		material.Set( "g_tNormal", Load( Pick( source, NormalSemantic, NormalSlots ), true ) ?? FlatNormal );
		if ( source?.Textures.FirstOrDefault( x => x.Slot == DetailSlot && x.Image?.Name.TrimStart( ',' ).StartsWith( CamoStart ) == true ).Image is { } camo && LoadCamo( camo ) is { } pattern )
		{
			var (x, y, _, _) = source.Settings.TryGetValue( "detailScale", out var own ) ? own : (1, 1, 0, 0);
			material.SetFeature( "F_DETAIL_TEXTURE", 1 );
			material.Set( "g_tDetail", pattern );
			material.Set( "g_tDetailMask", Texture.White );
			material.Set( "g_flDetailBlendFactor", 1f );
			material.Set( "g_vDetailTexCoordScale", new Vector2( x, y ) );
			// The engine turns and grows it around the middle, the game around the corner
			material.Set( "g_vDetailTexCoordOffset", new Vector2( x - 1, y - 1 ) / 2 );
		}
		if ( Glows( source ) || IsRedDot( source ) )
		{
			material.SetFeature( "F_SELF_ILLUM", 1 );
			material.Set( "g_tSelfIllumMask", Texture.White );
			material.Set( "g_flSelfIllumAlbedoFactor", 1f );
			material.Set( "g_flSelfIllumScale", 1f );
			material.Set( "g_flSelfIllumBrightness", 0f );
			material.Set( "g_vSelfIllumTint", Vector3.One );
		}
		else if ( ShineOf( source ) is not null )
		{
			// Never quite black, as something always shines on them
			material.SetFeature( "F_SELF_ILLUM", 1 );
			material.Set( "g_tSelfIllumMask", Texture.White );
			material.Set( "g_flSelfIllumAlbedoFactor", 1f );
			material.Set( "g_flSelfIllumScale", LeastLight );
			material.Set( "g_flSelfIllumBrightness", 0f );
			material.Set( "g_vSelfIllumTint", Vector3.One );
		}
		material.Set( "g_tAmbientOcclusion", Texture.White );
		return material;
	}

	/// <summary>Whether it only makes what's behind it brighter.</summary>
	internal static bool Adds( ZoneMaterial source ) => source is not null && (source.StateBits & 15) is 2 or 10 && (source.StateBits >> 4 & 15) == 2;

	/// <summary>
	/// The game doubles a gun's picture times its pattern the way both are on a screen. With real amounts of light
	/// that's a lot more than double, so the pattern has to be able to be brighter than white.
	/// </summary>
	Texture LoadCamo( ZoneImage image )
	{
		var key = $"{image.Name}#camo";
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( Decode( image, false ) is not { } decoded ) return null;
		// Guns are in brighter light there, where one sees the pattern of even the darkest
		const float EngineDoubles = 1.992f, Lit = 1.6f;
		float more = MapLight.Linear( 2 ) / EngineDoubles * Lit;
		var data = new byte[decoded.Data.Length * 2];
		for ( int i = 0; i < decoded.Data.Length; i++ ) MapLight.Put( data, i * 2, i % 4 == 3 ? 1 : MapLight.Linear( decoded.Data[i] / 255f ) * more );
		return _textures[key] = Texture.Create( decoded.Width, decoded.Height, ImageFormat.RGBA16161616F ).WithName( key ).WithData<byte>( data ).WithMips().Finish();
	}

	/// <summary>Whether it's as bright in the dark, such as signs and lava.</summary>
	static bool Glows( ZoneMaterial source ) => source is not null && (source.StateBits >> 4 & 15) is 0 or 1 or 2 && (source.TechniqueSet.Contains( "unlit" ) || source.TechniqueSet.Contains( "lava_molten" ));

	/// <summary>Whether it has holes where its picture is clear. For plants, only the name of the shader says so.</summary>
	static bool IsCut( ZoneMaterial source ) => source.TechniqueSet.Contains( "_t0" ) || source.TechniqueSet.Contains( "alphatest" );

	/// <summary>Whether it's grass or the top of a tree, which people walk through.</summary>
	public static bool IsLeaves( ZoneMaterial source ) => source?.TechniqueSet.Contains( "mc_ambient" ) == true;

	/// <summary>Whether it's the light in a red dot sight.</summary>
	public static bool IsRedDot( ZoneMaterial source ) => source?.TechniqueSet.Contains( "reflexsight" ) == true;

	/// <summary>How much larger the picture of a red dot is than the dot, as the rest of the glass has to stay clear.</summary>
	public const int DotRoom = 3;

	/// <summary>The game colours the dot, and only its picture's edge goes on over the glass.</summary>
	Texture LoadDot( ZoneImage image )
	{
		if ( image is null || Decode( image, false ) is not { } dot ) return Clear;
		int width = dot.Width * DotRoom, height = dot.Height * DotRoom;
		var data = new byte[width * height * 4];
		for ( int i = 0; i < data.Length; i += 4 ) data[i] = 255;
		for ( int y = 0; y < dot.Height; y++ )
			for ( int x = 0; x < dot.Width; x++ )
			{
				byte light = dot.Data[(y * dot.Width + x) * 4 + 1];
				int to = ((y + dot.Height) * width + x + dot.Width) * 4;
				data[to + 1] = data[to + 2] = light > 200 ? (byte)((light - 200) * 3) : (byte)0;
				data[to + 3] = Real( light );
			}
		return Upload( new( width, height, data ), $"{image.Name}#dot" );
	}

	static bool IsWater( ZoneMaterial source ) => source?.TechniqueSet.Contains( "water" ) == true;

	/// <summary>Whether it can't be seen and only keeps the light out.</summary>
	public static bool IsShade( ZoneMaterial source ) => source.TechniqueSet.Contains( "shadowcaster" ) || source.Name.EndsWith( "_gobo" );

	/// <summary>Whether it is multiplied with what's behind it, so that white leaves that as it is.</summary>
	public static bool Darkens( ZoneMaterial source ) => source is not null && (source.StateBits & 0xFF) == 0x31;

	/// <summary>A share of what's on the screen, as the share of real light that the engine works with.</summary>
	static byte Real( int share ) => (byte)MathF.Round( MapLight.Linear( share / 255f ) * 255 );

	/// <summary>The standard shader can't multiply, so white becomes clear instead. Black does when it's to be added.</summary>
	Texture LoadStain( ZoneImage image, bool adds )
	{
		if ( image is null || Decode( image, false ) is not { } decoded ) return Clear;
		var data = decoded.Data;
		for ( int i = 0; i < data.Length; i += 4 )
		{
			if ( adds )
			{
				byte most = Math.Max( data[i], Math.Max( data[i + 1], data[i + 2] ) );
				for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(most == 0 ? 0 : data[i + c] * 255 / most);
				data[i + 3] = Real( most );
				continue;
			}
			int least = Math.Min( data[i], Math.Min( data[i + 1], data[i + 2] ) ), cover = 255 - least;
			for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(cover == 0 ? 0 : (data[i + c] - least) * 255 / cover);
			data[i + 3] = (byte)(255 - Real( least ));
		}
		return Upload( decoded, $"{image.Name}#{(adds ? "light" : "stain")}" );
	}

	/// <summary>A material that already has the light on it, so that only the sun and lamps are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	public Material CreateLit( ZoneMaterial source, Texture light, string name, float cover )
	{
		source = host.Resolve( source );
		var material = Create( name, source, cover );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.SetFeature( "F_SECONDARY_UV", 1 );
		material.Set( "g_tSelfIllumMask", light );
		material.Set( "g_flSelfIllumAlbedoFactor", 1f );
		material.Set( "g_flSelfIllumScale", 1f );
		material.Set( "g_flSelfIllumBrightness", 0f );
		material.Set( "g_vSelfIllumTint", Vector3.One );
		material.Set( "g_bUseSecondaryUvForSelfIllum", true );
		// What the rest of the world gives off is already in there
		material.Set( "g_tAmbientOcclusion", Texture.Black );
		return material;
	}

	static ZoneImage Pick( ZoneMaterial material, int semantic, uint[] slots )
	{
		if ( material is null ) return null;
		foreach ( var slot in slots )
			foreach ( var t in material.Textures )
				if ( t.Slot == slot && t.Image is not null ) return t.Image;

		// Unknown shader: the game's tools mark real colour textures with "-g" in the name, masks don't have it
		var rest = material.Textures.Where( t => t.Semantic == semantic && t.Image is not null ).Select( t => t.Image ).ToArray();
		return rest.FirstOrDefault( x => x.Name.StartsWith( '~' ) && x.Name.Contains( "-g" ) ) ?? rest.FirstOrDefault();
	}

	/// <summary>Plain pictures like "$white" say nothing, but others can have the sign further on, like "~-grock$tombstone1_c".</summary>
	static bool IsBuiltIn( string name )
	{
		name = name.TrimStart( ',', '~' );
		return (name.StartsWith( "-g" ) ? name[2..] : name).StartsWith( '$' );
	}

	Texture Load( ZoneImage image, bool normal )
	{
		if ( image is null || IsBuiltIn( image.Name ) ) return null;
		var key = Key( image, normal );
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;

		if ( !_decoded.TryRemove( key, out var decoded ) ) decoded = Pack( image, normal );
		if ( decoded?.Levels is { } levels )
			texture = Texture.Create( decoded.Width, decoded.Height, decoded.Format ).WithMipSource( levels.Length, wanted => Fill( wanted, levels ) ).Finish();
		else if ( decoded is not null )
			texture = Texture.Create( decoded.Width, decoded.Height, normal ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888 ).WithData<byte>( decoded.Data ).WithMips().Finish();
		return _textures[key] = texture;
	}

	/// <summary>The graphics card asks for the levels it wants, and may do so again after it had to drop some.</summary>
	static void Fill( TextureMipRequest wanted, byte[][] levels )
	{
		foreach ( var level in wanted.Mips )
		{
			var data = levels[level.Level];
			int rows = Math.Max( 1, (level.Height + 3) / 4 ), row = data.Length / rows;
			for ( int i = 0; i < rows; i++ ) data.AsSpan( i * row, row ).CopyTo( level.Data[(i * level.RowPitch)..] );
		}
	}

	/// <summary>Like <see cref="Decode"/>, but as small as the game has it.</summary>
	Decoded Pack( ZoneImage image, bool normal )
	{
		try
		{
			if ( host.ReadImage( image ) is not { } pixels ) return null;
			if ( !pixels.IsPacked || !normal && pixels.Format == PixelFormat.Bc5 || pixels.Width % 4 != 0 || pixels.Height % 4 != 0 ) return Decode( image, normal );
			var all = pixels.Smaller.Prepend( pixels ).ToArray();
			// Those without smaller versions are pictures that are always as large
			if ( all.Length == 1 && pixels.Width > 4 ) return Decode( image, normal );
			if ( normal ) return new( pixels.Width, pixels.Height, null ) { Format = ImageFormat.BC7, Levels = all.Select( x => Bc7.Pack( DecodeNormal( x ), x.Width, x.Height, _rough ) ).ToArray() };
			return new( pixels.Width, pixels.Height, null ) { Format = pixels.Format switch { PixelFormat.Dxt1 => ImageFormat.DXT1_ONEBITALPHA, PixelFormat.Dxt3 => ImageFormat.DXT3, _ => ImageFormat.DXT5 }, Levels = all.Select( x => x.Data ).ToArray() };
		}
		catch ( InvalidDataException )
		{
			return Decode( image, normal );
		}
	}

	Decoded Decode( ZoneImage image, bool normal )
	{
		try
		{
			if ( host.ReadImage( image ) is { } pixels ) return new( pixels.Width, pixels.Height, normal ? DecodeNormal( pixels ) : TextureDecoder.ToRgba( pixels ) );
		}
		catch ( InvalidDataException e )
		{
			host.LogWarning( $"Couldn't read texture {image.Name}: {e.Message}" );
		}
		return null;
	}

	Texture Murk => field ??= Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { 34, 36, 34, 255 } ).Finish();

	Texture Clear => field ??= Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { 0, 0, 0, 0 } ).Finish();

	Texture FlatNormal => field ??= Texture.Create( 1, 1, ImageFormat.RGBA8888_LINEAR ).WithData( new byte[] { 128, 128, _rough, 255 } ).Finish();

	/// <summary>The standard shader wants a hemi-octahedral normal in red and green, and roughness in blue.</summary>
	byte[] DecodeNormal( Pixels p )
	{
		var data = TextureDecoder.ToRgba( p );
		// Two channel formats hold x and y in red and green; DXT5 normals keep x in alpha
		int xAt = p.Format == PixelFormat.Dxt5 ? 3 : 0;
		for ( int i = 0; i < data.Length; i += 4 )
		{
			float x = data[i + xAt] / 127.5f - 1, y = data[i + 1] / 127.5f - 1;
			float z = MathF.Sqrt( MathF.Max( 0, 1 - x * x - y * y ) );
			float scale = 1 / MathF.Max( MathF.Abs( x ) + MathF.Abs( y ) + z, 0.0001f );
			x *= scale;
			y *= scale;
			data[i] = (byte)Math.Clamp( (x + y + 1) * 127.5f + 0.5f, 0, 255 );
			data[i + 1] = (byte)Math.Clamp( (x - y + 1) * 127.5f + 0.5f, 0, 255 );
			data[i + 2] = _rough;
			data[i + 3] = 255;
		}
		return data;
	}
}
