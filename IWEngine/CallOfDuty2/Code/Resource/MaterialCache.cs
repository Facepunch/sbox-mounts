using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>Turns what the game's surfaces look like into s&amp;box materials, sharing them between models.</summary>
/// <param name="folder">Where its materials are said to be. Every map has a cache of its own, so that it can let go of all of it.</param>
sealed class MaterialCache( GameMount host, string folder = "materials" )
{
	const float Roughness = 0.75f;

	enum Use { Color, Cut, Bumps }

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string, Use), Texture> _textures = [];
	readonly System.Collections.Concurrent.ConcurrentDictionary<(string, Use), Decoded> _decoded = [];
	readonly object _lock = new();

	/// <summary>A picture that's ready to upload, with its smaller versions.</summary>
	/// <param name="Block">How many rows of the picture come together.</param>
	sealed record Decoded( int Width, int Height, byte[][] Levels, ImageFormat Format, int Block );

	/// <param name="oneSided">Never show its back, even if the game would.</param>
	public Material Get( string look, bool oneSided = false )
	{
		var key = oneSided ? $"{look}_front" : look;
		lock ( _lock )
		{
			if ( !_materials.TryGetValue( key, out var material ) ) _materials[key] = material = Create( key, oneSided ? host.LookOf( look ) with { TwoSided = false } : host.LookOf( look ) );
			return material;
		}
	}

	/// <summary>Read a surface's pictures ahead of time. Safe on any thread.</summary>
	public void Prepare( string name )
	{
		var look = host.LookOf( name );
		foreach ( var (picture, use) in new[] { (NameOf( look ), look.Blending == Blending.Cut ? Use.Cut : Use.Color), (look.Bumps, Use.Bumps) } )
		{
			if ( picture is null || use == Use.Color && look.Blending is Blending.Add or Blending.Darken || _decoded.ContainsKey( (picture, use) ) ) continue;
			lock ( _lock )
				if ( _textures.ContainsKey( (picture, use) ) ) continue;
			if ( Pack( picture, use, look ) is { } decoded ) _decoded[(picture, use)] = decoded;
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

	Material Create( string name, SurfaceLook look )
	{
		var material = Material.Create( $"mount://{GameMount.Id}/{folder}/{name}.vmat", "shaders/standard.shader", false );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		bool stains = look.Blending is Blending.Add or Blending.Darken;
		if ( stains || look.Blending == Blending.Blend ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( look.Blending == Blending.Cut ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( look.TwoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		// Fog would show all of what's mostly clear
		if ( look.Blending == Blending.Add ) material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", look.Water ? Murk : (stains ? LoadStain( look.Picture, look.Blending == Blending.Add ) : Load( NameOf( look ), look.Blending == Blending.Cut ? Use.Cut : Use.Color, look )) ?? Grey );
		material.Set( "g_tNormal", look.Water ? Wet : Load( look.Bumps, Use.Bumps, look ) ?? FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		if ( look.Glows ) Shine( material, Texture.White );
		return material;
	}

	static void Shine( Material material, Texture light )
	{
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tSelfIllumMask", light );
		material.Set( "g_flSelfIllumAlbedoFactor", 1f );
		material.Set( "g_flSelfIllumScale", 1f );
		material.Set( "g_flSelfIllumBrightness", 0f );
		material.Set( "g_vSelfIllumTint", Vector3.One );
	}

	/// <summary>A material that already has the light on it, so that only the sun and lamps that move are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	/// <param name="share">How much of it is left.</param>
	public Material CreateLit( string name, Texture light, int sheet, float share )
	{
		var material = Create( $"{name}_lit{sheet}_{share * 100:0}", host.LookOf( name ) );
		if ( share < 1 ) material.Set( "g_flOpacityScale", share );
		if ( light is null ) return material;
		Shine( material, light );
		material.SetFeature( "F_SECONDARY_UV", 1 );
		material.Set( "g_bUseSecondaryUvForSelfIllum", true );
		// What the rest of the world gives off is already in there
		material.Set( "g_tAmbientOcclusion", Texture.Black );
		return material;
	}

	/// <summary>A picture by itself, such as an icon, or null.</summary>
	public Texture LoadImage( string picture, string name ) =>
		host.ReadPicture( picture ) is { } pixels ? Texture.Create( pixels.Width, pixels.Height ).WithName( name ).WithData<byte>( TextureDecoder.ToRgba( pixels ) ).WithMips().Finish() : null;

	/// <summary>A share of what's on the screen, as the share of real light that the engine works with.</summary>
	static byte Real( int share ) => (byte)MathF.Round( Places.Linear( share / 255f ) * 255 );

	/// <summary>The standard shader can neither add nor multiply, so black or white becomes clear instead.</summary>
	Texture LoadStain( string picture, bool adds )
	{
		var key = ($"{picture}#{(adds ? "light" : "stain")}", Use.Color);
		if ( picture is null ) return Clear;
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( host.ReadImage( picture ) is not { } pixels ) return Clear;
		var data = TextureDecoder.ToRgba( pixels );
		if ( !adds ) Darken( data );
		else
			for ( int i = 0; i < data.Length; i += 4 )
			{
				byte most = Math.Max( data[i], Math.Max( data[i + 1], data[i + 2] ) );
				for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(most == 0 ? 0 : data[i + c] * 255 / most);
				data[i + 3] = Real( most );
			}
		return _textures[key] = Texture.Create( pixels.Width, pixels.Height ).WithData<byte>( data ).WithMips().Finish();
	}

	/// <summary>How bright the walls under stains look, more or less: what they throw back of the light that falls on them.</summary>
	const float UsualWall = 0.03f;

	/// <summary>Turn a picture that others are multiplied with into one that covers them. What it leaves of each colour can only be right for walls of the usual brightness.</summary>
	public static void Darken( byte[] data )
	{
		Span<float> real = stackalloc float[256];
		for ( int i = 0; i < 256; i++ ) real[i] = Places.Linear( i / 255f );
		for ( int i = 0; i < data.Length; i += 4 )
		{
			float least = real[Math.Min( data[i], Math.Min( data[i + 1], data[i + 2] ) )], cover = 1 - least;
			for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(cover <= 0 ? 0 : MathF.Pow( (real[data[i + c]] - least) / cover * UsualWall, 1 / 2.2f ) * 255);
			data[i + 3] = (byte)(cover * 255);
		}
	}

	Texture Load( string picture, Use use, SurfaceLook look )
	{
		if ( picture is null ) return null;
		if ( _textures.TryGetValue( (picture, use), out var texture ) ) return texture;
		if ( !_decoded.TryRemove( (picture, use), out var decoded ) ) decoded = Pack( picture, use, look );
		if ( decoded is null ) return _textures[(picture, use)] = null;
		var levels = decoded.Levels;
		var maker = Texture.Create( decoded.Width, decoded.Height, decoded.Format );
		return _textures[(picture, use)] = levels.Length > 1 ? maker.WithMipSource( levels.Length, wanted => Fill( wanted, levels, decoded.Block ) ).Finish()
			: decoded.Block == 1 ? maker.WithData<byte>( levels[0] ).WithMips().Finish() : maker.WithData<byte>( levels[0] ).Finish();
	}

	/// <summary>The engine's shader forgets the light on a wall when it also has a finer picture, so they are mixed beforehand.</summary>
	static bool HasDetail( SurfaceLook look ) => look.Detail is not null && look.Blending == Blending.None;
	static string NameOf( SurfaceLook look ) => HasDetail( look ) ? $"{look.Picture}+{look.Detail}*{look.DetailScale.U}" : look.Picture;

	/// <summary>Make a picture ready, as small as the game has it where that's possible.</summary>
	Decoded Pack( string picture, Use use, SurfaceLook look )
	{
		if ( use == Use.Color && HasDetail( look ) && host.ReadImage( look.Picture ) is { } coarse && host.ReadImage( look.Detail ) is { } fine )
		{
			var (width, height, mixed) = FinePicture.Mix( coarse, fine, look.DetailScale );
			return new( width, height, mixed, ImageFormat.DXT1, 4 );
		}
		if ( use == Use.Color ) picture = look.Picture;
		if ( host.ReadImage( picture ) is not { } pixels ) return null;
		var all = pixels.Smaller.Prepend( pixels ).ToArray();
		bool blocks = pixels.IsPacked && all.Length > 1 && pixels.Width % 4 == 0 && pixels.Height % 4 == 0;
		if ( use == Use.Cut )
		{
			var levels = Leaves.Shrink( TextureDecoder.ToRgba( pixels ), pixels.Width, pixels.Height );
			return new( pixels.Width, pixels.Height, levels, ImageFormat.RGBA8888, 1 );
		}
		if ( use == Use.Bumps && blocks ) return new( pixels.Width, pixels.Height, all.Select( x => Bc7.Pack( Bumps( x ), x.Width, x.Height, (byte)(Roughness * 255) ) ).ToArray(), ImageFormat.BC7, 4 );
		if ( use == Use.Color && blocks ) return new( pixels.Width, pixels.Height, all.Select( x => x.Data ).ToArray(), pixels.Format switch { PixelFormat.Dxt1 => ImageFormat.DXT1_ONEBITALPHA, PixelFormat.Dxt3 => ImageFormat.DXT3, _ => ImageFormat.DXT5 }, 4 );
		var data = use == Use.Bumps ? Bumps( pixels ) : TextureDecoder.ToRgba( pixels );
		return new( pixels.Width, pixels.Height, [data], use == Use.Color ? ImageFormat.RGBA8888 : ImageFormat.RGBA8888_LINEAR, 1 );
	}

	/// <summary>The standard shader wants a hemi-octahedral normal in red and green, and roughness in blue. The game has its sideways part in alpha.</summary>
	static byte[] Bumps( Pixels p )
	{
		var data = TextureDecoder.ToRgba( p );
		int across = p.Format is PixelFormat.Dxt5 or PixelFormat.Rgba8 or PixelFormat.LuminanceAlpha ? 3 : 0;
		for ( int i = 0; i < data.Length; i += 4 )
		{
			float x = data[i + across] / 127.5f - 1, y = data[i + 1] / 127.5f - 1;
			float z = MathF.Sqrt( MathF.Max( 0, 1 - x * x - y * y ) );
			float scale = 1 / MathF.Max( MathF.Abs( x ) + MathF.Abs( y ) + z, 0.0001f );
			(x, y) = (x * scale, y * scale);
			data[i] = (byte)Math.Clamp( (x + y + 1) * 127.5f + 0.5f, 0, 255 );
			data[i + 1] = (byte)Math.Clamp( (x - y + 1) * 127.5f + 0.5f, 0, 255 );
			(data[i + 2], data[i + 3]) = ((byte)(Roughness * 255), 255);
		}
		return data;
	}

	/// <summary>The graphics card asks for the levels it wants, and may do so again after it had to drop some.</summary>
	/// <param name="block">How many rows of the picture come together.</param>
	static void Fill( TextureMipRequest wanted, byte[][] levels, int block )
	{
		foreach ( var level in wanted.Mips )
		{
			var data = levels[level.Level];
			int rows = Math.Max( 1, (level.Height + block - 1) / block ), row = data.Length / rows;
			for ( int i = 0; i < rows; i++ ) data.AsSpan( i * row, row ).CopyTo( level.Data[(i * level.RowPitch)..] );
		}
	}

	static Texture Dot( ImageFormat format, byte r, byte g, byte b, byte a ) => Texture.Create( 1, 1, format ).WithData( new[] { r, g, b, a } ).Finish();

	/// <summary>The game works out the colour of water while it runs.</summary>
	Texture Murk => field ??= Dot( ImageFormat.RGBA8888, 38, 52, 62, 255 );
	Texture Wet => field ??= Dot( ImageFormat.RGBA8888_LINEAR, 128, 128, 40, 255 );
	/// <summary>In place of the few pictures that can't be read.</summary>
	Texture Grey => field ??= Dot( ImageFormat.RGBA8888, 120, 110, 95, 255 );
	Texture Clear => field ??= Dot( ImageFormat.RGBA8888, 0, 0, 0, 0 );
	Texture FlatNormal => field ??= Dot( ImageFormat.RGBA8888_LINEAR, 128, 128, (byte)(Roughness * 255), 255 );
}
