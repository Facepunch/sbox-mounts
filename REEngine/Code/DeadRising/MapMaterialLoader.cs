using Sandbox;
using System.Collections.Generic;
using System.IO;

namespace REEngine.DeadRising;

internal sealed class MapMaterialLoader( GameMount host, MapSource source, string prefix )
{
	readonly Dictionary<ItemMaterials.Surface, Material> cache = new();
	readonly Dictionary<string, Texture> images = new();

	internal Material Get( ItemMaterials.Surface surface )
	{
		if ( cache.TryGetValue( surface, out var value ) ) return value;
		var path = $"{prefix}_surface_{cache.Count}";
		var image = surface.Glass || surface.Color is null ? Texture.White : Load( surface );
		var material = MaterialLoader.Create( path, host.FlatNormal, image );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		if ( surface.Glass )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_flOpacityScale", surface.Shader == "env_mirror" ? 0.85f : 0.23f );
			material.Set( "g_vColorTint", new Vector3( 0.44f, 0.63f, 0.74f ) );
		}
		else if ( surface.Shader == "env_transparent" || surface.Mask is not null || surface.Color?.EndsWith( "_alba" ) == true )
		{
			if ( surface.Shader is "env_transparent" or "env_decal" )
				material.SetFeature( "F_TRANSLUCENT", 1 );
			else
			{
				material.SetFeature( "F_ALPHA_TEST", 1 );
				material.Set( "g_flAlphaTestReference", 0.4f );
			}
		}
		return cache[surface] = material;
	}

	Texture Load( ItemMaterials.Surface surface )
	{
		var key = surface.Color + "|" + surface.Mask;
		if ( images.TryGetValue( key, out var cached ) ) return cached;
		var bytes = source.Texture( surface.Color );
		var image = new ItemTexture( new AssetData( bytes ), bytes.Length );
		if ( surface.Mask is not null )
		{
			var coverage = source.Texture( surface.Mask );
			var mask = new ItemTexture( new AssetData( coverage ), coverage.Length, true );
			var pixels = Pixels( bytes, image );
			var alpha = Pixels( coverage, mask );
			for ( int y = 0; y < image.Height; ++y )
			{
				int row = y * mask.Height / image.Height * mask.Width;
				for ( int x = 0; x < image.Width; ++x )
					pixels[y * image.Width + x].a = alpha[row + x * mask.Width / image.Width].b;
			}

			return images[key] = Texture.Create( image.Width, image.Height )
				.WithData<Color32>( pixels ).WithMips().Finish();
		}

		var format = image.Bc7 ? ImageFormat.BC7 : ImageFormat.DXT1;
		return images[key] = Texture.Create( image.Width, image.Height, format )
			.WithMipSource( image.Levels.Length, request =>
			{
				foreach ( var mip in request ) image.Copy( bytes, mip.Level, mip.Data );
			} )
			.WithStaticUsage().Finish();
	}

	// Only cutouts and decals need a separate coverage channel. Keep
	// ordinary surfaces compressed and use their existing mip chains.
	static Color32[] Pixels( byte[] bytes, ItemTexture image )
	{
		var level = image.Levels[0];
		var data = new byte[level.RowSize * level.Rows];
		image.Copy( bytes, 0, data );
		var format = image.Bc7 ? ImageFormat.BC7 : ImageFormat.DXT1;
		using var texture = Texture.Create( image.Width, image.Height, format ).WithData( data ).Finish();
		var pixels = texture.GetPixels();
		if ( pixels is null || pixels.Length != image.Width * image.Height )
			throw new InvalidDataException( "Invalid scenery texture readback." );
		return pixels;
	}
}
