using System;
using System.Collections.Generic;
using SithEngine.Sith;

namespace SithEngine;

public readonly record struct SithSaberBladeSpec(
	string Id,
	Color CoreColor,
	Color InnerGlowColor,
	Color OuterGlowColor,
	Color EdgeColor,
	int Seed = 0,
	float CoreWidthRatio = 0.34f );

public readonly record struct SithSaberBladeTextures( Texture SideTexture, Texture TipTexture );

/// <summary>
/// Loads retail JKDF2 saber*1.mat (32x256 side) and saber*0.mat (32x32 tip) blade cards from GOBs,
/// and provides a procedural Blade Color Card Generator for MOTS and custom saber colors.
/// </summary>
public static class SithSaberBladeCardGenerator
{
	private static readonly Dictionary<string, SithSaberBladeTextures> TextureCache = new( StringComparer.OrdinalIgnoreCase );

	public static readonly IReadOnlyDictionary<string, SithSaberBladeSpec> MotsPresets =
		new Dictionary<string, SithSaberBladeSpec>( StringComparer.OrdinalIgnoreCase )
		{
			["mara_purple"] = new( "mara_purple", Color.White, new( 0.92f, 0.45f, 1.0f ), new( 0.68f, 0.12f, 0.92f ), new( 0.36f, 0.05f, 0.52f ), 101 ),
			["cyan"] = new( "cyan", Color.White, new( 0.55f, 0.98f, 1.0f ), new( 0.08f, 0.78f, 0.96f ), new( 0.04f, 0.38f, 0.58f ), 102 ),
			["silver"] = new( "silver", Color.White, new( 0.88f, 0.92f, 0.98f ), new( 0.62f, 0.68f, 0.78f ), new( 0.34f, 0.38f, 0.46f ), 103 ),
			["gold"] = new( "gold", Color.White, new( 1.0f, 0.92f, 0.45f ), new( 0.95f, 0.70f, 0.08f ), new( 0.55f, 0.34f, 0.03f ), 104 ),
			["crimson"] = new( "crimson", Color.White, new( 1.0f, 0.36f, 0.32f ), new( 0.85f, 0.05f, 0.08f ), new( 0.42f, 0.02f, 0.04f ), 105 ),
		};

	public static SithSaberBladeTextures GetOrCreateForColor( SithMount mount, SithSaberColor color )
	{
		string key = $"jkdf2_{color}";
		if ( TextureCache.TryGetValue( key, out var cached ) && cached.SideTexture is not null && cached.TipTexture is not null )
			return cached;

		var (sideMat, tipMat) = GetRetailMatNames( color );
		if ( mount is not null && TryLoadRetailCards( mount, key, sideMat, tipMat, out var retail ) )
		{
			TextureCache[key] = retail;
			return retail;
		}

		var generated = GenerateBladeCards( GetDefaultSpec( color ) );
		TextureCache[key] = generated;
		return generated;
	}

	public static SithSaberBladeTextures GetOrCreateForSpec( SithSaberBladeSpec spec )
	{
		string key = $"gen_{spec.Id}";
		if ( TextureCache.TryGetValue( key, out var cached ) && cached.SideTexture is not null && cached.TipTexture is not null )
			return cached;

		var generated = GenerateBladeCards( spec );
		TextureCache[key] = generated;
		return generated;
	}

	public static SithSaberBladeTextures GenerateBladeCards( SithSaberBladeSpec spec )
	{
		const int sideW = 32;
		const int sideH = 256;
		const int tipSize = 32;

		var sidePixels = new byte[sideW * sideH * 4];
		var tipPixels = new byte[tipSize * tipSize * 4];

		float coreHalf = Math.Clamp( spec.CoreWidthRatio, 0.15f, 0.6f );

		// 32x256 vertical blade card matching retail saber*1.mat horizontal core-to-glow falloff + subtle vertical shimmer.
		for ( int y = 0; y < sideH; y++ )
		{
			float wave = 0.92f + 0.08f * MathF.Sin( (y * 0.1963495f) + spec.Seed * 1.7f )
				+ 0.05f * MathF.Sin( (y * 0.5890486f) + spec.Seed * 3.1f );

			for ( int x = 0; x < sideW; x++ )
			{
				float u = MathF.Abs( ((x + 0.5f) / sideW) * 2f - 1f ); // 0 at center, 1 at outer edge
				float jitter = (((Hash( x, y, spec.Seed ) & 0xFF) / 255f) - 0.5f) * 0.06f;
				float d = Math.Clamp( u + jitter, 0f, 1f );

				var c = SampleBladeRamp( spec, d, coreHalf ) * wave;
				int idx = (y * sideW + x) * 4;
				sidePixels[idx] = ToByte( c.r );
				sidePixels[idx + 1] = ToByte( c.g );
				sidePixels[idx + 2] = ToByte( c.b );
				sidePixels[idx + 3] = 255;
			}
		}

		// 32x32 circular tip/base card matching retail saber*0.mat (alpha=0 outside circle).
		const float center = (tipSize - 1) * 0.5f;
		const float maxRadius = 15.25f;
		for ( int y = 0; y < tipSize; y++ )
		{
			for ( int x = 0; x < tipSize; x++ )
			{
				float dx = x - center;
				float dy = y - center;
				float dist = MathF.Sqrt( dx * dx + dy * dy );
				int idx = (y * tipSize + x) * 4;

				if ( dist > maxRadius )
				{
					tipPixels[idx] = 0;
					tipPixels[idx + 1] = 0;
					tipPixels[idx + 2] = 0;
					tipPixels[idx + 3] = 0;
					continue;
				}

				float d = Math.Clamp( dist / maxRadius, 0f, 1f );
				var c = SampleBladeRamp( spec, d, coreHalf );
				tipPixels[idx] = ToByte( c.r );
				tipPixels[idx + 1] = ToByte( c.g );
				tipPixels[idx + 2] = ToByte( c.b );
				tipPixels[idx + 3] = 255;
			}
		}

		var sideTex = Texture.Create( sideW, sideH, ImageFormat.RGBA8888 )
			.WithName( $"sith_saber_side_{spec.Id}" )
			.WithData( sidePixels )
			.WithStaticUsage()
			.Finish();

		var tipTex = Texture.Create( tipSize, tipSize, ImageFormat.RGBA8888 )
			.WithName( $"sith_saber_tip_{spec.Id}" )
			.WithData( tipPixels )
			.WithStaticUsage()
			.Finish();

		return new SithSaberBladeTextures( sideTex, tipTex );
	}

	private static bool TryLoadRetailCards( SithMount mount, string cacheKey, string sideMatName, string tipMatName, out SithSaberBladeTextures result )
	{
		result = default;
		if ( !mount.TryResolveMaterialEntry( sideMatName, out var sideEntry ) ||
			!mount.TryResolveMaterialEntry( tipMatName, out var tipEntry ) )
			return false;

		var palette = mount.DefaultPalette;
		if ( palette is null )
			return false;

		var sideData = MatFile.Parse( sideEntry.ReadBytes(), palette, sideEntry.InternalPath );
		var tipData = MatFile.Parse( tipEntry.ReadBytes(), palette, tipEntry.InternalPath );
		if ( sideData.Width <= 0 || sideData.Height <= 0 || tipData.Width <= 0 || tipData.Height <= 0 )
			return false;

		int sideBytes = sideData.Width * sideData.Height * 4;
		int tipBytes = tipData.Width * tipData.Height * 4;
		var sideSlice = sideData.RgbaData.Length == sideBytes ? sideData.RgbaData : sideData.RgbaData[..sideBytes];
		var tipSlice = tipData.RgbaData.Length == tipBytes ? tipData.RgbaData : tipData.RgbaData[..tipBytes];

		var sideTex = Texture.Create( sideData.Width, sideData.Height, ImageFormat.RGBA8888 )
			.WithName( $"sith_saber_retail_side_{cacheKey}" )
			.WithData( sideSlice )
			.WithStaticUsage()
			.Finish();

		var tipTex = Texture.Create( tipData.Width, tipData.Height, ImageFormat.RGBA8888 )
			.WithName( $"sith_saber_retail_tip_{cacheKey}" )
			.WithData( tipSlice )
			.WithStaticUsage()
			.Finish();

		result = new SithSaberBladeTextures( sideTex, tipTex );
		return true;
	}

	private static (string SideMat, string TipMat) GetRetailMatNames( SithSaberColor color ) => color switch
	{
		SithSaberColor.Blue => ("saberblue1.mat", "saberblue0.mat"),
		SithSaberColor.DarkRed => ("saberdred1.mat", "saberdred0.mat"),
		SithSaberColor.Green => ("sabergreen1.mat", "sabergreen0.mat"),
		SithSaberColor.Orange => ("saberorange1.mat", "saberorange0.mat"),
		SithSaberColor.Red => ("saberred1.mat", "saberred0.mat"),
		SithSaberColor.Purple => ("saberpurple1.mat", "saberpurple0.mat"),
		SithSaberColor.Yellow => ("saberyellow1.mat", "saberyellow0.mat"),
		_ => ("sabergreen1.mat", "sabergreen0.mat")
	};

	private static SithSaberBladeSpec GetDefaultSpec( SithSaberColor color ) => color switch
	{
		SithSaberColor.Blue => new( "blue", Color.White, new( 0.65f, 0.80f, 1.0f ), new( 0.25f, 0.55f, 1.0f ), new( 0.14f, 0.26f, 0.48f ), 1 ),
		SithSaberColor.Red => new( "red", Color.White, new( 1.0f, 0.48f, 0.42f ), new( 1.0f, 0.14f, 0.12f ), new( 0.45f, 0.05f, 0.05f ), 2 ),
		SithSaberColor.DarkRed => new( "darkred", Color.White, new( 0.95f, 0.30f, 0.24f ), new( 0.72f, 0.04f, 0.04f ), new( 0.34f, 0.02f, 0.02f ), 3 ),
		SithSaberColor.Yellow => new( "yellow", Color.White, new( 1.0f, 0.96f, 0.55f ), new( 1.0f, 0.86f, 0.10f ), new( 0.48f, 0.38f, 0.04f ), 4 ),
		SithSaberColor.Orange => new( "orange", Color.White, new( 1.0f, 0.72f, 0.35f ), new( 1.0f, 0.45f, 0.05f ), new( 0.48f, 0.18f, 0.02f ), 5 ),
		SithSaberColor.Purple => new( "purple", Color.White, new( 0.86f, 0.55f, 1.0f ), new( 0.65f, 0.20f, 1.0f ), new( 0.32f, 0.08f, 0.50f ), 6 ),
		_ => new( "green", Color.White, new( 0.68f, 1.0f, 0.62f ), new( 0.05f, 0.92f, 0.10f ), new( 0.14f, 0.34f, 0.06f ), 0 )
	};

	private static Color SampleBladeRamp( SithSaberBladeSpec spec, float d, float coreHalf )
	{
		if ( d <= coreHalf )
			return spec.CoreColor;

		float t = (d - coreHalf) / MathF.Max( 0.01f, 1f - coreHalf );
		if ( t < 0.35f )
			return Color.Lerp( spec.CoreColor, spec.InnerGlowColor, t / 0.35f );
		if ( t < 0.75f )
			return Color.Lerp( spec.InnerGlowColor, spec.OuterGlowColor, (t - 0.35f) / 0.40f );

		return Color.Lerp( spec.OuterGlowColor, spec.EdgeColor, (t - 0.75f) / 0.25f );
	}

	private static uint Hash( int x, int y, int seed )
	{
		uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
		h = (h ^ (h >> 13)) * 1274126177u;
		return h ^ (h >> 16);
	}

	private static byte ToByte( float v ) => (byte)Math.Clamp( (int)MathF.Round( v * 255f ), 0, 255 );
}
