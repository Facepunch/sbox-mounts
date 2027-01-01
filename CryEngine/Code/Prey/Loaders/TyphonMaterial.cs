using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using Prey.Formats;
using Prey.Textures;

namespace Prey;

/// <summary>A texture's pixels, packed and with every size of it, ready to be made into one. Smallest first.</summary>
internal sealed record TextureData( string Name, ImageFormat Format, int Width, int Height, int Mips, byte[] Data )
{
	/// <summary>What there is of it to put into a texture, until that's been done.</summary>
	public byte[] Data { get; private set; } = Data;

	/// <summary>Reads it once more, for when its texture has gone.</summary>
	public Func<TextureData> Again { get; set; }

	/// <summary>Main thread only.</summary>
	public Texture Create()
	{
		var from = Data is null ? Again?.Invoke() : this;
		if ( from?.Data is not { } data )
			return null;
		var texture = Texture.Create( from.Width, from.Height, from.Format ).WithName( Name ).WithMips( from.Mips ).WithData( data ).WithStaticUsage().Finish();
		// A map's take up gigabytes together, and the graphics card has them now
		if ( Again is not null )
			Data = null;
		return texture;
	}

	/// <summary>The same without its largest sizes, for a packing that has sixteen bytes to four by four pixels.</summary>
	public TextureData Within( int size )
	{
		int width = Width, height = Height, mips = Mips, left = Data.Length;
		for ( ; mips > 1 && Math.Max( width, height ) > size; mips-- )
		{
			left -= (width + 3) / 4 * ((height + 3) / 4) * 16;
			(width, height) = (Math.Max( width / 2, 1 ), Math.Max( height / 2, 1 ));
		}
		return mips == Mips || left <= 0 ? this : new TextureData( Name, Format, width, height, mips, Data.AsSpan( 0, left ).ToArray() );
	}

	/// <summary>A texture of the game just as it is. Any thread.</summary>
	public static TextureData Read( PreyGameMount host, string path, int maxSize )
	{
		if ( DdsFile.Read( host.Files.Read, path, maxSize ) is not { } file )
			return null;
		// Pictures for screens only have the one size, and would flicker from further away
		if ( file.Mips.Count == 1 && Math.Max( file.Mips[0].Width, file.Mips[0].Height ) > 16 && (file.Format is DdsFile.Packing.Bc1 or DdsFile.Packing.Bc3 or DdsFile.Packing.Bgra) )
		{
			return host.Remember( $"{path}|{maxSize}|flat2", () =>
			{
				var flat = Pixels.From( file ).Clear( file ).Fitted( Math.Max( maxSize, 1024 ) );
				var sizes = flat.EncodeSurface( out int count, false );
				return new TextureData( path, ImageFormat.BC7, flat.Width, flat.Height, count, sizes );
			} );
		}
		var format = file.Format switch
		{
			DdsFile.Packing.Bc1 => ImageFormat.DXT1,
			DdsFile.Packing.Bc3 => ImageFormat.DXT5,
			DdsFile.Packing.Bc7 => ImageFormat.BC7,
			_ => ImageFormat.Default,
		};
		if ( format == ImageFormat.Default )
			return null;

		int total = 0;
		foreach ( var mip in file.Mips )
			total += mip.Data.Length;
		var data = new byte[total];
		foreach ( var mip in file.Mips )
		{
			total -= mip.Data.Length;
			mip.Data.AsSpan().CopyTo( data.AsSpan( total ) );
		}
		return new TextureData( path, format, file.Mips[0].Width, file.Mips[0].Height, file.Mips.Count, data );
	}

	/// <summary>A surface's normals and roughness, made for s&amp;box's shaders. Any thread.</summary>
	public static TextureData ReadSurface( PreyGameMount host, string path, float shininess, int maxSize )
	{
		if ( DdsFile.Read( host.Files.Read, path, maxSize ) is not { Format: DdsFile.Packing.Bc5 or DdsFile.Packing.Bc5Signed } normals )
			return null;
		var surface = Pixels.Surface( normals, DdsFile.ReadGloss( host.Files.Read, path, maxSize ), shininess );
		var data = surface.EncodeSurface( out int mips );
		return new TextureData( $"{path}_{shininess:0}", ImageFormat.BC7, surface.Width, surface.Height, mips, data );
	}

	/// <summary>What a Typhon mirrors, and the strands it's cut into. Any thread.</summary>
	public static TextureData ReadOil( PreyGameMount host, string color, float[] strength, int maxSize )
	{
		if ( DdsFile.Read( host.Files.Read, color, maxSize ) is not { } file || Pixels.From( file ) is not { } strands )
			return null;
		var oil = strands.Clear( file ).Oiled( strength );
		var data = oil.EncodeSurface( out int mips, false );
		return new TextureData( $"{color}_oil", ImageFormat.BC7, oil.Width, oil.Height, mips, data );
	}

	/// <summary>The light that's always on a Typhon, as its skin mirrors it. Any thread.</summary>
	public static TextureData ReadSheen( PreyGameMount host, string normals, int maxSize )
	{
		if ( DdsFile.Read( host.Files.Read, normals, maxSize ) is not { Format: DdsFile.Packing.Bc5 or DdsFile.Packing.Bc5Signed } bumps )
			return null;
		var sheen = Pixels.Sheen( Pixels.Surface( bumps, null, 0 ) );
		var data = sheen.EncodeSurface( out int mips, false );
		return new TextureData( $"{normals}_sheen", ImageFormat.BC7, sheen.Width, sheen.Height, mips, data );
	}

	/// <summary>Someone's eye. Any thread.</summary>
	public static TextureData ReadEye( PreyGameMount host, string color, float[] iris )
	{
		if ( DdsFile.Read( host.Files.Read, color, 512 ) is not { } file || Pixels.From( file ) is not { } eye )
			return null;
		var made = eye.Clear( file ).Eyed( iris );
		var data = made.EncodeSurface( out int mips, false );
		return new TextureData( $"{color}_{iris[0]:0.00}_{iris[1]:0.00}_{iris[2]:0.00}", ImageFormat.BC7, made.Width, made.Height, mips, data );
	}

	/// <summary>A robot's colour, with how much of it is metal beside that. Any thread.</summary>
	public static TextureData ReadMetal( PreyGameMount host, string color, string mirrors, float[] strength, int maxSize )
	{
		if ( Pixels.From( DdsFile.Read( host.Files.Read, color, maxSize ) ) is not { } diffuse || Pixels.From( DdsFile.Read( host.Files.Read, mirrors, maxSize ) ) is not { } shine )
			return null;
		var metal = Pixels.Metal( diffuse, shine, strength );
		var data = metal.EncodeSurface( out int mips, false );
		return new TextureData( $"{color}_metal", ImageFormat.BC7, metal.Width, metal.Height, mips, data );
	}
}

/// <summary>
/// What a creature is covered in, for s&amp;box's standard shader. For a Typhon that's black strands cut out of a texture
/// that creeps along the body, in layers, and some of them glow. For a robot it's painted metal.
/// </summary>
internal sealed class TyphonMaterial( MaterialKey key ) : ResourceLoader<PreyGameMount>
{
	const int MaxSize = 2048, MaxSurface = 1024;

	/// <summary>A material and its textures, read ahead. Any thread.</summary>
	internal sealed record Prepared( MaterialFile Material, TextureData Color, TextureData Surface, TextureData Glow )
	{
		/// <summary>The colour says how much of it is metal.</summary>
		public bool Metal { get; init; }

		/// <summary>It's a Typhon's black skin, of which there's only what it mirrors.</summary>
		public bool Oil { get; init; }
		public TextureData Sheen { get; init; }
	}

	/// <summary>How much more a Typhon mirrors here than in the game, where all that's around them is brighter to begin with.</summary>
	const float Wetter = 1.4f;
	const float SheenBrightness = -1.6f;

	internal static Prepared Prepare( PreyGameMount host, MaterialKey key )
	{
		var material = MaterialFile.Read( host.Files.Read( key.File ), key.File )[key.Index];
		string Map( string name ) => material.Maps.TryGetValue( name, out var map ) && host.Files.Exists( map.Path ) ? map.Path : null;
		var color = Map( "Diffuse" );
		var normals = Map( "Bumpmap" );
		// Fine grain that repeats many times over can't be had beside a colour that doesn't
		if ( normals is not null && material.Maps["Bumpmap"].TileU > 8 )
			normals = null;
		var glow = Glows( material ) ? material.Glow is { } from && host.Files.Exists( from.Path ) ? from.Path : Map( "Diffuse" ) : null;
		TextureData metal = null;
		if ( (key.File.Contains( "/robots/", StringComparison.OrdinalIgnoreCase ) || OfPeople( key ) && material.Shader.Equals( "Illum", StringComparison.OrdinalIgnoreCase )) && material.AlphaTest <= 0 && material.Opacity > 0.995f && color is not null && Map( "Specular" ) is { } mirrors )
		{
			var strength = material.Specular is { Length: 3 } its ? its : new float[] { 1, 1, 1 };
			var name = $"{color}|{strength[0]:0.00}|metal";
			metal = host.ReadTexture( name, () => host.Remember( name, () => TextureData.ReadMetal( host, color, mirrors, strength, MaxSurface ) ) );
		}
		TextureData oil = null, sheen = null, eye = null;
		if ( material.IsEye && material.Iris is { } iris && color is not null )
		{
			var name = $"{color}|{iris[0]:0.00}|{iris[1]:0.00}|{iris[2]:0.00}|eye";
			eye = host.ReadTexture( name, () => host.Remember( name, () => TextureData.ReadEye( host, color, iris ) ) );
		}
		// One layer of it is dust, and mirrors nothing
		if ( IsSkin( material ) && color is not null && material.Specular is { Length: 3 } wet && wet[0] > 0.02f )
		{
			var strength = new[] { wet[0] * Wetter, wet[1] * Wetter, wet[2] * Wetter };
			var name = $"{color}|{strength[0]:0.000}|oil";
			oil = host.ReadTexture( name, () => host.Remember( name, () => TextureData.ReadOil( host, color, strength, MaxSurface ) ) );
			var light = $"{normals}|sheen";
			if ( glow is null && normals is not null )
				sheen = host.ReadTexture( light, () => host.Remember( light, () => TextureData.ReadSheen( host, normals, 512 ) ) );
		}
		return new Prepared( material,
			oil ?? metal ?? eye ?? (color is null ? null : host.ReadTexture( color, () => TextureData.Read( host, color, MaxSize ) )),
			normals is null ? null : host.ReadTexture( $"{normals}|{material.Shininess:0}", () => host.Remember( $"{normals}|{material.Shininess:0}", () => TextureData.ReadSurface( host, normals, material.Shininess, MaxSurface ) ) ),
			glow is null ? null : host.ReadTexture( glow, () => TextureData.Read( host, glow, MaxSize ) ) ) { Metal = metal is not null, Oil = oil is not null, Sheen = sheen };
	}

	/// <summary>What people wear and carry.</summary>
	static bool OfPeople( MaterialKey key ) => key.File.Contains( "/humans/", StringComparison.OrdinalIgnoreCase ) || key.File.Contains( "/characters/player/", StringComparison.OrdinalIgnoreCase ) || key.File.Contains( "/weapons/", StringComparison.OrdinalIgnoreCase );

	/// <summary>The strands that Typhon are made of.</summary>
	static bool IsSkin( MaterialFile material )
		=> material.AlphaTest > 0 && material.Opacity > 0.995f && material.Maps.TryGetValue( "Diffuse", out var strands ) && strands.Path.Contains( "phantom_rework", StringComparison.OrdinalIgnoreCase );

	internal static bool Glows( MaterialFile material )
	{
		var e = material.Emittance;
		return e is { Length: >= 4 } && MathF.Max( e[0], MathF.Max( e[1], e[2] ) ) * e[3] > 0.05f;
	}

	protected override async Task<object> LoadAsync()
	{
		var host = Host;
		var prepared = host.TakePrepared( key ) ?? Prepare( host, key );
		if ( !ThreadSafe.IsMainThread )
			await GameTask.MainThread();
		return Create( host, prepared );
	}

	Material Create( PreyGameMount host, Prepared prepared )
	{
		var from = prepared.Material;
		var material = Material.Create( Path, "shaders/complex.shader" );
		material.Set( "g_tColor", host.UseTexture( prepared.Color ) ?? Defaults.White );
		material.Set( "g_tNormal", host.UseTexture( prepared.Surface ) ?? Defaults.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Defaults.White );
		material.Set( "g_tMetalness", Defaults.Black );
		if ( prepared.Metal )
			material.SetFeature( "F_METALNESS_TEXTURE", 1 );
		else
			material.Set( "g_flMetalness", prepared.Oil ? 1f : 0f );
		material.Set( "g_vColorTint", prepared.Oil ? Vector3.One : new Vector3( ToGamma( from.Diffuse[0] ), ToGamma( from.Diffuse[1] ), ToGamma( from.Diffuse[2] ) ) );

		if ( from.IsShell )
		{
			// Nothing of it is seen until its Weaver raises it
			shells.TryAdd( key.Name, true );
			material.Set( "g_tColor", Defaults.Clear );
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", 0.5f );
			return material;
		}

		// A collar with nothing to it
		if ( prepared.Color is null && OfPeople( key ) && !from.IsLens )
			material.Set( "g_vColorTint", new Vector3( 0.2f, 0.2f, 0.22f ) );
		if ( from.TwoSided && OfPeople( key ) && from.Opacity > 0.995f )
			material.SetFeature( "F_RENDER_BACKFACES", 1 );

		if ( from.Maps.TryGetValue( "Diffuse", out var color ) )
		{
			material.Set( "g_vTexCoordScale", new Vector2( color.TileU, color.TileV ) );
			material.Set( "g_vTexCoordScrollSpeed", new Vector2( color.MoveU, color.MoveV ) );
		}

		if ( from.IsLens )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_tColor", Defaults.White );
			material.Set( "g_vColorTint", new Vector3( 0.6f, 0.63f, 0.65f ) );
			material.Set( "g_flOpacityScale", 0.12f );
		}
		else if ( from.IsHair && (from.AlphaTest > 0 || from.Opacity < 0.995f) )
		{
			// Thin hair fades out in the game. What there's enough of is there, here
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", from.Opacity < 0.995f ? 0.3f : Math.Clamp( from.AlphaTest * 0.6f, 0.2f, 0.5f ) );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
		}
		else if ( from.Opacity < 0.995f )
		{
			// An eye's glow, which fades out around it
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_flOpacityScale", from.Opacity );
		}
		else if ( from.AlphaTest > 0 )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", cuts[key.Name] = Math.Clamp( from.AlphaTest, 0.02f, 0.98f ) );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
		}

		if ( prepared.Glow is not null )
		{
			lit.TryAdd( key.Name, true );
			var e = from.Emittance;
			float most = MathF.Max( e[0], MathF.Max( e[1], e[2] ) );
			material.SetFeature( "F_SELF_ILLUM", 1 );
			// The mesh has the glow's own coordinates in its second set
			material.SetFeature( "F_SECONDARY_UV", 1 );
			material.Set( "g_bUseSecondaryUvForSelfIllum", 1 );
			material.Set( "g_tSelfIllumMask", host.UseTexture( prepared.Glow ) );
			material.Set( "g_vSelfIllumTint", new Vector3( ToGamma( e[0] / most ), ToGamma( e[1] / most ), ToGamma( e[2] / most ) ) );
			// The game's go from a dim 25 to 500, for a camera that adjusts to them. Here they're nearer each other
			material.Set( "g_flSelfIllumBrightness", Math.Clamp( MathF.Log2( MathF.Sqrt( most * e[3] ) * 0.35f ), -3f, 3.5f ) );
			material.Set( "g_flSelfIllumScale", 1f );
			material.Set( "g_flSelfIllumAlbedoFactor", 0f );
			if ( from.Glow is { } glow )
				material.Set( "g_vSelfIllumScrollSpeed", new Vector2( glow.MoveU, glow.MoveV ) );
		}
		else if ( prepared.Sheen is not null )
		{
			material.SetFeature( "F_SELF_ILLUM", 1 );
			material.SetFeature( "F_SECONDARY_UV", 1 );
			material.Set( "g_bUseSecondaryUvForSelfIllum", 1 );
			material.Set( "g_tSelfIllumMask", host.UseTexture( prepared.Sheen ) );
			material.Set( "g_vSelfIllumTint", Vector3.One );
			material.Set( "g_flSelfIllumBrightness", SheenBrightness );
			material.Set( "g_flSelfIllumScale", 1f );
			material.Set( "g_flSelfIllumAlbedoFactor", 0f );
			// It would pass over the bumps as one walks by. Here it can't tell, and drifts along them by itself
			material.Set( "g_vSelfIllumScrollSpeed", new Vector2( 0.015f, 0.06f ) );
		}

		return material;
	}

	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> cuts = new();
	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> shells = new(), lit = new();

	/// <summary>How much of its strands one of these leaves out, which can't be asked of the material itself.</summary>
	internal static float CutOf( Material material )
	{
		return cuts.TryGetValue( NameOf( material ), out float cut ) ? cut : 0.02f;
	}

	/// <summary>It's a Weaver's shield, or something on it glows. That can't be asked of it either.</summary>
	internal static bool IsShell( Material material ) => shells.ContainsKey( NameOf( material ) );
	internal static bool Lit( Material material ) => lit.ContainsKey( NameOf( material ) );

	static string NameOf( Material material )
	{
		var name = material.Name ?? "";
		return name.Substring( name.LastIndexOf( '/' ) + 1 ).Split( '.' )[0];
	}

	static float ToGamma( float x ) => x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow( x, 1 / 2.4f ) - 0.055f;
}

/// <summary>For materials that lack one of their textures.</summary>
internal static class Defaults
{
	static Texture white, black, flat, matte, clear;
	public static Texture White => white.IsValid() ? white : white = Plain( "white", 255, 255, 255, 255 );
	public static Texture Black => black.IsValid() ? black : black = Plain( "black", 0, 0, 0, 255 );
	public static Texture FlatNormal => flat.IsValid() ? flat : flat = Plain( "flat", 128, 128, 90, 255 );

	public static Texture Clear => clear.IsValid() ? clear : clear = Plain( "clear", 255, 255, 255, 0 );

	/// <summary>Flat, and doesn't shine.</summary>
	public static Texture Matte => matte.IsValid() ? matte : matte = Plain( "matte", 128, 128, 255, 255 );

	static Texture Plain( string name, params byte[] pixel )
	{
		var data = new byte[64];
		for ( int i = 0; i < 64; i++ )
			data[i] = pixel[i & 3];
		return Texture.Create( 4, 4 ).WithName( $"mount://{PreyGameMount.Id}/plain/{name}.vtex" ).WithData( data ).Finish();
	}
}
