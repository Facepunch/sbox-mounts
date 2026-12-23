using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>Turns the game's materials into s&amp;box ones, sharing them between models.</summary>
sealed partial class MaterialCache( GameMount host )
{
	// Texture slots are hashes of their shader names, best first. Characters use the second colour one,
	// next to masks that are marked as colour too; the last is the first layer of blended materials.
	static readonly uint[] ColorSlots = [0xA0AB1041, 0xF039EC2D, 0xB607C0FE, 0xDD64512E, 0xC07DBFB8];
	static readonly uint[] NormalSlots = [0x59D30D0F, 0x942CBFF0, 0x1ACA7E8C, 0x1ACA8A8E];
	const int ColorSemantic = 2, NormalSemantic = 5;
	const float Roughness = 0.75f;

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, Decoded> _decoded = new( StringComparer.OrdinalIgnoreCase );
	readonly object _lock = new();

	/// <summary>A texture that's ready to upload.</summary>
	sealed record Decoded( int Width, int Height, byte[] Data );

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
			if ( Decode( image, normal ) is { } decoded ) _decoded[Key( image, normal )] = decoded;
		}
	}

	/// <summary>Let go of materials and their textures, or those of every map so far would fill the graphics card. What's still on something stays there.</summary>
	public void Forget( IEnumerable<ZoneMaterial> materials )
	{
		lock ( _lock )
			foreach ( var material in materials.Select( host.Resolve ).Where( x => x is not null ) )
			{
				_materials.Remove( material.Name );
				foreach ( var (image, normal) in new[] { (Pick( material, ColorSemantic, ColorSlots ), false), (Pick( material, NormalSemantic, NormalSlots ), true) } )
				{
					if ( image is null ) continue;
					_textures.Remove( Key( image, normal ) );
					_decoded.TryRemove( Key( image, normal ), out _ );
				}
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

	Material Create( string name, ZoneMaterial source )
	{
		var material = Material.Create( $"mount://{host.Ident}/materials/{name.Replace( '*', '_' ).Replace( ':', '_' )}.vmat", "shaders/standard.shader", false );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );

		// Low bits of the state word: source and destination blend, then "alpha test off"
		uint state = source?.StateBits ?? 0x812;
		uint from = state & 15, to = state >> 4 & 15;
		bool adds = from == 2 && to == 2;
		if ( to is 6 or 2 || Darkens( source ) ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( source is not null && state != 0 && (state & 0x800) == 0 ) material.SetFeature( "F_ALPHA_TEST", 1 );

		// The clear front of an eye only has masks, no colour
		bool clear = source?.TechniqueSet.Contains( "eye_cornea" ) == true;
		if ( clear ) material.SetFeature( "F_TRANSLUCENT", 1 );
		// Fog would show all of what's mostly clear
		if ( adds ) material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", clear ? Clear : Darkens( source ) || adds ? LoadStain( Pick( source, ColorSemantic, ColorSlots ), adds ) : Load( Pick( source, ColorSemantic, ColorSlots ), false ) ?? Texture.White );
		if ( IsWater( source ) && Pick( source, ColorSemantic, ColorSlots ) is null ) material.Set( "g_tColor", Murk );
		material.Set( "g_tNormal", Load( Pick( source, NormalSemantic, NormalSlots ), true ) ?? FlatNormal );
		if ( Glows( source ) )
		{
			material.SetFeature( "F_SELF_ILLUM", 1 );
			material.Set( "g_tSelfIllumMask", Texture.White );
			material.Set( "g_flSelfIllumAlbedoFactor", 1f );
			material.Set( "g_flSelfIllumScale", 1f );
			material.Set( "g_flSelfIllumBrightness", 0f );
			material.Set( "g_vSelfIllumTint", Vector3.One );
		}
		material.Set( "g_tAmbientOcclusion", Texture.White );
		return material;
	}

	/// <summary>Whether it's as bright in the dark, such as signs and lava.</summary>
	static bool Glows( ZoneMaterial source ) => source is not null && (source.StateBits >> 4 & 15) is 0 or 1 or 2 && (source.TechniqueSet.Contains( "unlit" ) || source.TechniqueSet.Contains( "lava_molten" ));

	static bool IsWater( ZoneMaterial source ) => source?.TechniqueSet.Contains( "water" ) == true;

	/// <summary>Whether it can't be seen and only keeps the light out.</summary>
	public static bool IsShade( ZoneMaterial source ) => source.TechniqueSet.Contains( "shadowcaster" );

	/// <summary>Whether it is multiplied with what's behind it, so that white leaves that as it is.</summary>
	public static bool Darkens( ZoneMaterial source ) => source is not null && (source.StateBits & 0xFF) == 0x31;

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
				data[i + 3] = most;
				continue;
			}
			int least = Math.Min( data[i], Math.Min( data[i + 1], data[i + 2] ) ), cover = 255 - least;
			for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(cover == 0 ? 0 : (data[i + c] - least) * 255 / cover);
			data[i + 3] = (byte)cover;
		}
		return Upload( decoded, $"{image.Name}#{(adds ? "light" : "stain")}" );
	}

	/// <summary>A material that already has the light on it, so that only the sun and lamps are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	public Material CreateLit( ZoneMaterial source, Texture light, string name )
	{
		source = host.Resolve( source );
		var material = Create( name, source );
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

	/// <summary>A picture that shines by itself.</summary>
	public Material CreatePlain( Texture picture, string name, float brightness )
	{
		var material = Material.Create( $"mount://{host.Ident}/materials/{name}.vmat", "shaders/standard.shader", false );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tColor", picture ?? Texture.Black );
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.Black );
		material.Set( "g_tSelfIllumMask", Texture.White );
		material.Set( "g_flSelfIllumAlbedoFactor", 1f );
		material.Set( "g_flSelfIllumScale", brightness );
		material.Set( "g_flSelfIllumBrightness", 0f );
		material.Set( "g_vSelfIllumTint", Vector3.One );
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
		name = name.TrimStart( '~' );
		return (name.StartsWith( "-g" ) ? name[2..] : name).StartsWith( '$' );
	}

	Texture Load( ZoneImage image, bool normal )
	{
		if ( image is null || IsBuiltIn( image.Name ) ) return null;
		var key = Key( image, normal );
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;

		if ( !_decoded.TryRemove( key, out var decoded ) ) decoded = Decode( image, normal );
		if ( decoded is not null )
			texture = Texture.Create( decoded.Width, decoded.Height, normal ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888 ).WithData<byte>( decoded.Data ).WithMips().Finish();
		return _textures[key] = texture;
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

	Texture FlatNormal => field ??= Texture.Create( 1, 1, ImageFormat.RGBA8888_LINEAR ).WithData( new byte[] { 128, 128, (byte)(Roughness * 255), 255 } ).Finish();

	/// <summary>The standard shader wants a hemi-octahedral normal in red and green, and roughness in blue.</summary>
	static byte[] DecodeNormal( Pixels p )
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
			data[i + 2] = (byte)(Roughness * 255);
			data[i + 3] = 255;
		}
		return data;
	}
}
