using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>Turns what the game's surfaces look like into s&amp;box materials, sharing them between models.</summary>
/// <param name="folder">Where its materials are said to be. Every map has a cache of its own, so that it can let go of all of it.</param>
sealed class MaterialCache( GameMount host, string folder = "materials" )
{
	const float Roughness = 0.8f;

	readonly Dictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Texture> _textures = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, Pixels> _decoded = new( StringComparer.OrdinalIgnoreCase );
	readonly object _lock = new();

	/// <param name="oneSided">Never show its back, even if the game would.</param>
	/// <param name="track">Which of a vehicle's tracks it's for, as each of them moves by itself.</param>
	public Material Get( string look, bool oneSided = false, int track = -1 )
	{
		var key = oneSided ? $"{look}_front" : look;
		if ( track >= 0 ) key = RollingParts.NameOf( key, track );
		lock ( _lock )
		{
			if ( !_materials.TryGetValue( key, out var material ) ) _materials[key] = material = Create( key, oneSided ? host.LookOf( look ) with { TwoSided = false } : host.LookOf( look ) );
			return material;
		}
	}

	/// <summary>Read a surface's picture ahead of time. Safe on any thread.</summary>
	public void Prepare( string look )
	{
		if ( host.LookOf( look ).Picture is not { } picture || _decoded.ContainsKey( picture ) ) return;
		lock ( _lock )
			if ( _textures.ContainsKey( picture ) ) return;
		if ( host.ReadPicture( picture ) is { } pixels ) _decoded[picture] = pixels;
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
		material.Set( "g_tColor", (stains ? LoadStain( look.Picture, look.Blending == Blending.Add ) : Load( look.Picture, look.Blending == Blending.Cut )) ?? Texture.White );
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		if ( look.ScrollU != 0 || look.ScrollV != 0 ) material.Set( "g_vTexCoordScrollSpeed", new Vector2( look.ScrollU, look.ScrollV ) );
		return material;
	}

	/// <summary>A material that already has the light on it, so that only lamps that move are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	/// <param name="share">How much of it is left.</param>
	public Material CreateLit( string name, Texture light, int sheet, float share )
	{
		var material = Create( $"{name}_lit{sheet}_{share * 100:0}", host.LookOf( name ) );
		if ( share < 1 ) material.Set( "g_flOpacityScale", share );
		if ( light is null ) return material;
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

	/// <summary>A picture by itself, such as an icon, or null.</summary>
	public Texture LoadImage( string picture, string name ) =>
		host.ReadPicture( picture ) is { } pixels ? Texture.Create( pixels.Width, pixels.Height ).WithName( name ).WithData<byte>( TextureDecoder.ToRgba( pixels ) ).WithMips().Finish() : null;

	/// <summary>A share of what's on the screen, as the share of real light that the engine works with.</summary>
	static byte Real( int share ) => (byte)MathF.Round( Places.Linear( share / 255f ) * 255 );

	/// <summary>The standard shader can neither add nor multiply, so black or white becomes clear instead.</summary>
	Texture LoadStain( string picture, bool adds )
	{
		var key = $"{picture}#{(adds ? "light" : "stain")}";
		if ( picture is null ) return Clear;
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( host.ReadPicture( picture ) is not { } pixels ) return Clear;
		var data = TextureDecoder.ToRgba( pixels );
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
		return _textures[key] = Texture.Create( pixels.Width, pixels.Height ).WithData<byte>( data ).WithMips().Finish();
	}

	/// <param name="holes">Parts of it can't be seen at all.</param>
	Texture Load( string picture, bool holes = false )
	{
		if ( picture is null ) return null;
		if ( _textures.TryGetValue( picture, out var texture ) ) return texture;
		if ( !_decoded.TryRemove( picture, out var pixels ) )
		{
			if ( host.ReadPicture( picture ) is not { } read ) return null;
			pixels = read;
		}
		if ( holes )
		{
			var levels = Leaves.Shrink( TextureDecoder.ToRgba( pixels ), pixels.Width, pixels.Height );
			texture = Texture.Create( pixels.Width, pixels.Height ).WithMipSource( levels.Length, wanted => Fill( wanted, levels, 1 ) ).Finish();
		}
		else if ( pixels.IsPacked && pixels.Smaller.Length > 0 && pixels.Width % 4 == 0 && pixels.Height % 4 == 0 )
		{
			var levels = pixels.Smaller.Prepend( pixels ).Select( x => x.Data ).ToArray();
			var format = pixels.Format switch { PixelFormat.Dxt1 => ImageFormat.DXT1_ONEBITALPHA, PixelFormat.Dxt3 => ImageFormat.DXT3, _ => ImageFormat.DXT5 };
			texture = Texture.Create( pixels.Width, pixels.Height, format ).WithMipSource( levels.Length, wanted => Fill( wanted, levels ) ).Finish();
		}
		else texture = Texture.Create( pixels.Width, pixels.Height ).WithData<byte>( TextureDecoder.ToRgba( pixels ) ).WithMips().Finish();
		return _textures[picture] = texture;
	}

	/// <summary>The graphics card asks for the levels it wants, and may do so again after it had to drop some.</summary>
	/// <param name="block">How many rows of the picture come together.</param>
	static void Fill( TextureMipRequest wanted, byte[][] levels, int block = 4 )
	{
		foreach ( var level in wanted.Mips )
		{
			var data = levels[level.Level];
			int rows = Math.Max( 1, (level.Height + block - 1) / block ), row = data.Length / rows;
			for ( int i = 0; i < rows; i++ ) data.AsSpan( i * row, row ).CopyTo( level.Data[(i * level.RowPitch)..] );
		}
	}

	Texture Clear => field ??= Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithData( new byte[] { 0, 0, 0, 0 } ).Finish();
	Texture FlatNormal => field ??= Texture.Create( 1, 1, ImageFormat.RGBA8888_LINEAR ).WithData( new byte[] { 128, 128, (byte)(Roughness * 255), 255 } ).Finish();
}
