using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>Turns what the game's surfaces look like into s&amp;box materials, sharing them between models.</summary>
/// <param name="folder">Where its materials are said to be. Every map has a cache of its own, so that it can let go of all of it.</param>
sealed class MaterialCache( GameMount host, string folder = "materials" )
{
	const byte Rough = 204;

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
		var material = SurfaceMaker.Create( $"mount://{GameMount.Id}/{folder}/{name}.vmat" );
		bool stains = look.Blending is Blending.Add or Blending.Darken;
		if ( stains || look.Blending == Blending.Blend ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( look.Blending == Blending.Cut ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( look.TwoSided ) material.SetFeature( "F_RENDER_BACKFACES", 1 );
		// Fog would show all of what's mostly clear
		if ( look.Blending == Blending.Add ) material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", (stains ? LoadStain( look.Picture, look.Blending == Blending.Add ) : Load( look.Picture, look.Blending == Blending.Cut )) ?? Texture.White );
		material.Set( "g_tNormal", FlatNormal );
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
		if ( light is not null ) SurfaceMaker.Light( material, light );
		return material;
	}

	/// <summary>A picture by itself, such as an icon, or null.</summary>
	public Texture LoadImage( string picture, string name ) => host.ReadPicture( picture ) is { } pixels ? PlainOf( pixels ).Upload( name ) : null;

	static PackedPicture PlainOf( Pixels pixels ) => PackedPicture.Plain( pixels.Width, pixels.Height, TextureDecoder.ToRgba( pixels ) );

	/// <summary>The standard shader can neither add nor multiply, so black or white becomes clear instead.</summary>
	Texture LoadStain( string picture, bool adds )
	{
		var key = $"{picture}#{(adds ? "light" : "stain")}";
		if ( picture is null ) return Clear;
		if ( _textures.TryGetValue( key, out var texture ) ) return texture;
		if ( host.ReadPicture( picture ) is not { } pixels ) return Clear;
		var plain = PlainOf( pixels );
		var data = plain.Levels[0];
		if ( adds ) SurfaceMaker.Brighten( data );
		else
			for ( int i = 0; i < data.Length; i += 4 )
			{
				byte least = Math.Min( data[i], Math.Min( data[i + 1], data[i + 2] ) );
				int cover = 255 - least;
				for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(cover == 0 ? 0 : (data[i + c] - least) * 255 / cover);
				data[i + 3] = (byte)(255 - RealLight.Share( least ));
			}
		return _textures[key] = plain.Upload();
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
		var packed = holes ? new( pixels.Width, pixels.Height, Leaves.Shrink( TextureDecoder.ToRgba( pixels ), pixels.Width, pixels.Height ), ImageFormat.RGBA8888, 1 ) : PackedPicture.Blocks( pixels ) ?? PlainOf( pixels );
		return _textures[picture] = packed.Upload();
	}

	Texture Clear => field ??= SurfaceMaker.Dot( 0, 0, 0, 0 );
	Texture FlatNormal => field ??= SurfaceMaker.Dot( 128, 128, Rough, 255, true );
}
