using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>Turns what the game's surfaces look like into s&amp;box materials, sharing them between models.</summary>
/// <param name="folder">Where its materials are said to be. Every map has a cache of its own, so that it can let go of all of it.</param>
sealed class MaterialCache( GameMount host, string folder = "materials" )
{
	const byte Roughness = 191;

	enum Use { Color, Cut, Bumps }

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string, Use), Texture> _textures = [];
	readonly System.Collections.Concurrent.ConcurrentDictionary<(string, Use), PackedPicture> _decoded = [];
	readonly object _lock = new();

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
		var material = SurfaceMaker.Create( $"mount://{GameMount.Id}/{folder}/{name}.vmat" );
		bool stains = look.Blending is Blending.Add or Blending.Darken;
		if ( stains || look.Blending == Blending.Blend ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( look.Blending == Blending.Cut ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( look.TwoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		// Fog would show all of what's mostly clear
		if ( look.Blending == Blending.Add ) material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", look.Water ? Murk : (stains ? LoadStain( look.Picture, look.Blending == Blending.Add ) : Load( NameOf( look ), look.Blending == Blending.Cut ? Use.Cut : Use.Color, look )) ?? Grey );
		material.Set( "g_tNormal", look.Water ? Wet : Load( look.Bumps, Use.Bumps, look ) ?? FlatNormal );
		if ( look.Glows ) SurfaceMaker.Shine( material, Texture.White );
		return material;
	}

	/// <summary>A material that already has the light on it, so that only the sun and lamps that move are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	/// <param name="share">How much of it is left.</param>
	public Material CreateLit( string name, Texture light, int sheet, float share )
	{
		var material = Create( $"{name}_lit{sheet}_{share * 100:0}", host.LookOf( name ) );
		if ( share < 1 ) material.Set( "g_flOpacityScale", share );
		if ( light is null ) return material;
		SurfaceMaker.Light( material, light );
		return material;
	}

	/// <summary>A picture by itself, such as an icon, or null.</summary>
	public Texture LoadImage( string picture, string name ) =>
		host.ReadPicture( picture ) is { } pixels ? Texture.Create( pixels.Width, pixels.Height ).WithName( name ).WithData<byte>( TextureDecoder.ToRgba( pixels ) ).WithMips().Finish() : null;

	/// <summary>The standard shader can neither add nor multiply, so black or white becomes clear instead.</summary>
	Texture LoadStain( string picture, bool adds )
	{
		var key = ($"{picture}#{(adds ? "light" : "stain")}", Use.Color);
		if ( picture is null ) return Clear;
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( host.ReadImage( picture ) is not { } pixels ) return Clear;
		var data = TextureDecoder.ToRgba( pixels );
		if ( adds ) SurfaceMaker.Brighten( data );
		else Darken( data );
		return _textures[key] = Texture.Create( pixels.Width, pixels.Height ).WithData<byte>( data ).WithMips().Finish();
	}

	/// <summary>How bright the walls under stains look, more or less: what they throw back of the light that falls on them.</summary>
	const float UsualWall = 0.03f;

	/// <summary>Turn a picture that others are multiplied with into one that covers them. What it leaves of each colour can only be right for walls of the usual brightness.</summary>
	public static void Darken( byte[] data )
	{
		Span<float> real = stackalloc float[256];
		for ( int i = 0; i < 256; i++ ) real[i] = RealLight.Linear( i / 255f );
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
		return _textures[(picture, use)] = decoded?.Upload();
	}

	/// <summary>The engine's shader forgets the light on a wall when it also has a finer picture, so they are mixed beforehand.</summary>
	static bool HasDetail( SurfaceLook look ) => look.Detail is not null && look.Blending == Blending.None;
	static string NameOf( SurfaceLook look ) => HasDetail( look ) ? $"{look.Picture}+{look.Detail}*{look.DetailScale.U}" : look.Picture;

	/// <summary>Make a picture ready, as small as the game has it where that's possible.</summary>
	PackedPicture Pack( string picture, Use use, SurfaceLook look )
	{
		if ( use == Use.Color && HasDetail( look ) && host.ReadImage( look.Picture ) is { } coarse && host.ReadImage( look.Detail ) is { } fine )
		{
			var (width, height, mixed) = FinePicture.Mix( coarse, fine, look.DetailScale );
			return new( width, height, mixed, ImageFormat.DXT1, 4 );
		}
		if ( use == Use.Color ) picture = look.Picture;
		if ( host.ReadImage( picture ) is not { } pixels ) return null;
		if ( use == Use.Cut ) return new( pixels.Width, pixels.Height, Leaves.Shrink( TextureDecoder.ToRgba( pixels ), pixels.Width, pixels.Height ), ImageFormat.RGBA8888, 1 );
		// The game has their sideways part in alpha
		if ( use == Use.Bumps ) return PackedPicture.Bumps( pixels, pixels.Format is PixelFormat.Dxt5 or PixelFormat.Rgba8 or PixelFormat.LuminanceAlpha ? 3 : 0, Roughness );
		return PackedPicture.Blocks( pixels ) ?? PackedPicture.Plain( pixels.Width, pixels.Height, TextureDecoder.ToRgba( pixels ) );
	}

	/// <summary>The game works out the colour of water while it runs.</summary>
	Texture Murk => field ??= SurfaceMaker.Dot( 38, 52, 62, 255 );
	Texture Wet => field ??= SurfaceMaker.Dot( 128, 128, 40, 255, true );
	/// <summary>In place of the few pictures that can't be read.</summary>
	Texture Grey => field ??= SurfaceMaker.Dot( 120, 110, 95, 255 );
	Texture Clear => field ??= SurfaceMaker.Dot( 0, 0, 0, 0 );
	Texture FlatNormal => field ??= SurfaceMaker.Dot( 128, 128, Roughness, 255, true );
}
