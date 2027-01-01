using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>Turns the game's materials into s&amp;box ones, sharing them between models.</summary>
/// <param name="folder">Where its materials are said to be. Every map has a cache of its own, so that it can let go of all of it.</param>
sealed class MaterialCache( GameMount host, string folder = "materials" )
{
	// Texture slots are hashes of their shader names. Blended materials have more, for the layers above the first
	static uint[] ColorSlots => [0xA0AB1041];
	static uint[] NormalSlots => [0x59D30D0F];
	const int ColorSemantic = 2, NormalSemantic = 5;
	const byte Rough = 191;

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, PackedPicture> _decoded = new( StringComparer.OrdinalIgnoreCase );
	readonly object _lock = new();

	public Material Get( ZoneMaterial source )
	{
		source = host.Resolve( source );
		var name = source?.Name ?? "missing";
		lock ( _lock )
		{
			if ( !_materials.TryGetValue( name, out var material ) ) _materials[name] = material = Create( name, source );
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
			if ( Pack( image, normal ) is { } decoded ) _decoded[Key( image, normal )] = decoded;
		}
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
		PackedPicture decoded = null;
		await GameTask.RunInThreadAsync( () => decoded = PictureOf( source ) );
		await GameTask.MainThread();
		return decoded?.Upload( name );
	}

	/// <summary>A material's picture by itself, such as an icon.</summary>
	public Texture LoadImage( ZoneMaterial source, string name ) => PictureOf( source )?.Upload( name );

	PackedPicture PictureOf( ZoneMaterial source )
	{
		source = host.Resolve( source );
		var image = Pick( source, ColorSemantic, ColorSlots ) ?? source?.Textures.Select( x => x.Image ).FirstOrDefault( x => x is not null );
		return image is null ? null : Decode( image );
	}

	static string Key( ZoneImage image, bool normal ) => normal ? $"{image.Name}#normal" : image.Name;

	Material Create( string name, ZoneMaterial source )
	{
		var material = SurfaceMaker.Create( $"mount://{GameMount.Id}/{folder}/{name.Replace( '*', '_' ).Replace( ':', '_' )}.vmat" );

		// Low bits of the state word: source and destination blend, then "alpha test off"
		uint state = source?.StateBits ?? 0x812;
		uint from = state & 15, to = state >> 4 & 15;
		// Light beams only add as much as there's room for
		bool adds = from is 2 or 10 && to == 2;
		if ( to is 6 or 2 || Darkens( source ) ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( source is not null && state != 0 && ((state & 0x800) == 0 || IsLeaves( source )) ) material.SetFeature( "F_ALPHA_TEST", 1 );

		// The clear front of an eye only has masks, no colour
		bool clear = source?.TechniqueSet.Contains( "eye_cornea" ) == true;
		if ( clear ) material.SetFeature( "F_TRANSLUCENT", 1 );
		// Fog would show all of what's mostly clear
		if ( adds ) material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", clear ? Clear : Darkens( source ) || adds ? LoadStain( Pick( source, ColorSemantic, ColorSlots ), adds ) : Load( Pick( source, ColorSemantic, ColorSlots ), false ) ?? Texture.White );
		// The game works out its colour, and the picture is only there to mark it
		if ( IsWater( source ) ) material.Set( "g_tColor", Murk );
		material.Set( "g_tNormal", Load( Pick( source, NormalSemantic, NormalSlots ), true ) ?? FlatNormal );
		if ( Glows( source ) ) SurfaceMaker.Shine( material, Texture.White );
		return material;
	}

	/// <summary>Whether it's as bright in the dark, such as signs and lava.</summary>
	static bool Glows( ZoneMaterial source ) => source is not null && (source.StateBits >> 4 & 15) is 0 or 1 or 2 && (source.TechniqueSet.Contains( "unlit" ) || source.TechniqueSet.Contains( "lava_molten" ));

	/// <summary>Whether it's the top of a tree. The game cuts out its leaves without saying so in the material.</summary>
	public static bool IsLeaves( ZoneMaterial source ) => source?.TechniqueSet.Contains( "treecanopy" ) == true;

	static bool IsWater( ZoneMaterial source ) => source?.TechniqueSet.Contains( "water" ) == true;

	/// <summary>Whether it can't be seen and only keeps the light out.</summary>
	public static bool IsShade( ZoneMaterial source ) => source.TechniqueSet.Contains( "shadowcaster" ) || source.Name.EndsWith( "_gobo" );

	/// <summary>Whether it is multiplied with what's behind it, so that white leaves that as it is.</summary>
	public static bool Darkens( ZoneMaterial source ) => source is not null && (source.StateBits & 0xFF) == 0x31;

	/// <summary>The standard shader can't multiply, so white becomes clear instead. Black does when it's to be added.</summary>
	Texture LoadStain( ZoneImage image, bool adds )
	{
		if ( image is null || Decode( image ) is not { } decoded ) return Clear;
		var data = decoded.Levels[0];
		if ( adds ) SurfaceMaker.Brighten( data );
		else
			for ( int i = 0; i < data.Length; i += 4 )
			{
				byte least = Math.Min( data[i], Math.Min( data[i + 1], data[i + 2] ) );
				int cover = 255 - least;
				for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(cover == 0 ? 0 : (data[i + c] - least) * 255 / cover);
				data[i + 3] = (byte)(255 - RealLight.Share( least ));
			}
		return decoded.Upload( $"{image.Name}#{(adds ? "light" : "stain")}" );
	}

	/// <summary>A material that already has the light on it, so that only the sun and lamps are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	public Material CreateLit( ZoneMaterial source, Texture light, string name )
	{
		source = host.Resolve( source );
		var material = Create( name, source );
		SurfaceMaker.Light( material, light );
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
		return _textures[key] = decoded?.Upload();
	}

	/// <summary>A picture ready to upload, as small as the game has it.</summary>
	PackedPicture Pack( ZoneImage image, bool normal )
	{
		if ( Read( image ) is not { } pixels ) return null;
		// Two channel formats hold x and y in red and green; DXT5 normals keep x in alpha
		if ( normal ) return PackedPicture.Bumps( pixels, pixels.Format == PixelFormat.Dxt5 ? 3 : 0, Rough );
		return PackedPicture.Blocks( pixels ) ?? PackedPicture.Plain( pixels.Width, pixels.Height, TextureDecoder.ToRgba( pixels ) );
	}

	PackedPicture Decode( ZoneImage image ) => Read( image ) is { } pixels ? PackedPicture.Plain( pixels.Width, pixels.Height, TextureDecoder.ToRgba( pixels ) ) : null;

	Pixels? Read( ZoneImage image )
	{
		try { return host.ReadImage( image ); }
		catch ( InvalidDataException e ) { host.LogWarning( $"Couldn't read texture {image.Name}: {e.Message}" ); }
		return null;
	}

	Texture Murk => field ??= SurfaceMaker.Dot( 34, 36, 34, 255 );
	Texture Clear => field ??= SurfaceMaker.Dot( 0, 0, 0, 0 );
	Texture FlatNormal => field ??= SurfaceMaker.Dot( 128, 128, Rough, 255, true );
}
