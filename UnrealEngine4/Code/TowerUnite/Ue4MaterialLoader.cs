using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class Ue4MaterialLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing material package {_package}" );
		var description = UeMaterial.Resolve( parsed, _package, Host );
		return Create( Host, Path, description );
	}

	internal static Material? Create( TowerUniteMount host, string path, UeMaterialDescription description )
	{
		var material = Material.Create( path, "shaders/towerunite/pbr.shader" );
		if ( material == null ) return null;

		_ = LoadTexture( description.ColorTexture, "UseColorMap", "g_tColor" );
		_ = LoadTexture( description.NormalTexture, "UseNormalMap", "g_tNormal" );
		_ = LoadTexture( description.EmissiveTexture, "UseEmissiveMap", "g_tEmissive" );
		_ = LoadTexture( description.OpacityTexture, "UseOpacityMap", "g_tOpacity" );
		_ = LoadTexture( description.RoughnessTexture, "UseRoughnessMap", "g_tRough" );
		_ = LoadTexture( description.MetallicTexture, "UseMetallicMap", "g_tMetal" );
		_ = LoadTexture( description.TintMaskTexture, "UseTintMask", "g_tTintMask" );
		var maskTexture = description.MaskTexture;
		if ( !string.IsNullOrEmpty( maskTexture ) && maskTexture.EndsWith( "/100_white", StringComparison.OrdinalIgnoreCase ) )
			maskTexture = null;
		_ = LoadTexture( maskTexture, "UseMaskMap", "g_tMask" );

		// Energy shields use a grid texture as an additive glow, not an opaque lit surface.
		var energyShield = path.Contains( "EnergyShield", StringComparison.OrdinalIgnoreCase )
			|| description.BaseMaterialPackage.Contains( "MoonEnergyShield", StringComparison.OrdinalIgnoreCase );
		if ( energyShield )
		{
			description.UseAlphaTest = false;
			description.UseTranslucent = false;
			description.UseAdditiveBlend = true;
			description.UseUnlit = true;
		}
		if ( description.UseAlphaTest ) material.SetFeature( "UseAlphaTest", 1 );
		if ( description.UseTranslucent ) material.SetFeature( "UseTranslucent", 1 );
		if ( description.UseAdditiveBlend ) material.SetFeature( "UseAdditiveBlend", 1 );
		if ( description.UseTwoSided ) material.SetFeature( "UseTwoSided", 1 );
		if ( description.UseUnlit ) material.SetFeature( "Unlit", 1 );

		material.Set( "g_vColorTint", new Vector3( description.ColorTint.X, description.ColorTint.Y, description.ColorTint.Z ) );
		material.Set( "g_vEmissiveColor", new Vector3( description.EmissiveColor.X, description.EmissiveColor.Y, description.EmissiveColor.Z ) );
		// Unlit materials use the scale for output brightness; preserve their default full-bright look.
		material.Set( "g_flEmissiveScale", description.UseUnlit ? 1f : description.EmissiveScale );
		material.Set( "g_flRoughness", Math.Clamp( description.Roughness, 0.04f, 4f ) );
		var allowStrongMetal = maskTexture != null || !string.IsNullOrEmpty( description.MetallicTexture ) || description.HasMetallicOverride;
		material.Set( "g_flMetalness", Math.Clamp( description.Metallic, 0f, allowStrongMetal ? 1f : 0.1f ) );
		material.Set( "g_flAlphaCutoff", description.Cutoff );
		material.Set( "g_flOpacity", description.Opacity );
		material.Set( "g_vUvScale", new Vector2( description.UvTransform.X, description.UvTransform.Y ) );
		material.Set( "g_vUvOffset", new Vector2( description.UvTransform.Z, description.UvTransform.W ) );
		if ( description.UvRotation != 0f ) material.Set( "g_flUvRotation", description.UvRotation );
		if ( description.HueShift != 0f || description.Desaturation != 0f )
		{
			material.SetFeature( "UseColorAdjust", 1 );
			material.Set( "g_flHueShift", description.HueShift );
			material.Set( "g_flDesaturation", description.Desaturation );
		}
		if ( description.UseEmissiveAlpha ) material.SetFeature( "UseEmissiveAlpha", 1 );
		if ( description.UseWorldAligned )
		{
			material.SetFeature( "UseWorldAligned", 1 );
			material.Set( "g_flWorldTiling", MathF.Max( 1f, description.WorldAlignedTiling ) );
		}

		var stem = path;
		var slash = stem.LastIndexOf( '/' );
		var name = slash >= 0 ? stem[( slash + 1 )..] : stem;
		var needsGlassReflection = name.Contains( "buildingwindowhouse", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "m_glass_coloredblue5", StringComparison.OrdinalIgnoreCase )
			|| description.BaseMaterialPackage.Contains( "GlassMaster", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "glass", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "windowcheap", StringComparison.OrdinalIgnoreCase );
		var needsWaterReflection = name.Contains( "waterocean", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "plazaocean", StringComparison.OrdinalIgnoreCase )
			|| description.BaseMaterialPackage.Contains( "M_Water", StringComparison.OrdinalIgnoreCase );
		var needsCarReflection = name.StartsWith( "sedan.", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "sedan_", StringComparison.OrdinalIgnoreCase );
		if ( needsGlassReflection || needsCarReflection || needsWaterReflection )
		{
			var cube = GetEnvironmentCube( room: false );
			if ( cube is { IsError: false } )
			{
				material.SetFeature( "UseEnvCube", 1 );
				material.Set( "g_tEnvCube", cube );
				material.Set( "g_flEnvStrength", needsWaterReflection ? 0.16f : needsCarReflection ? 0.28f : 0.42f );
			}
		}
		return material;

		Texture? LoadTexture( string? texturePackage, string feature, string parameter )
		{
			if ( string.IsNullOrEmpty( texturePackage ) ) return null;
			try
			{
				var texture = Texture.Load( host.TextureResourcePath( texturePackage ) );
				if ( texture is not { IsError: false } ) return null;
				material.SetFeature( feature, 1 );
				material.Set( parameter, texture );
				return texture;
			}
			catch ( Exception )
			{
				return null;
			}
		}
	}

	static Texture? _skyCube;
	static Texture? _roomCube;

	internal static Texture? GetEnvironmentCube( bool room )
	{
		if ( room )
		{
			if ( _roomCube is { IsError: false } existingRoom ) return existingRoom;
			return _roomCube = CreateEnvironmentCube( room: true );
		}
		if ( _skyCube is { IsError: false } existingSky ) return existingSky;
		return _skyCube = CreateEnvironmentCube( room: false );
	}

	static Texture? CreateEnvironmentCube( bool room )
	{
		const int size = 32;
		var data = new byte[size * size * 4 * 6];
		for ( var face = 0; face < 6; face++ )
		{
			for ( var y = 0; y < size; y++ )
			{
				var v = 2f * y / ( size - 1 ) - 1f;
				for ( var x = 0; x < size; x++ )
				{
					var u = 2f * x / ( size - 1 ) - 1f;
					(float dx, float dy, float dz) = face switch
					{
						0 => (1f, -v, -u),
						1 => (-1f, -v, u),
						2 => (u, 1f, v),
						3 => (u, -1f, -v),
						4 => (u, -v, 1f),
						_ => (-u, -v, -1f)
					};
					var up = dz / MathF.Sqrt( dx * dx + dy * dy + dz * dz );
					Color32 color;
					if ( room )
					{
						if ( face == 4 ) color = new Color32( 236, 232, 221, 255 );
						else if ( face == 5 ) color = new Color32( 72, 62, 52, 255 );
						else if ( up >= 0f ) color = Mix( new Color32( 150, 142, 132, 255 ), new Color32( 214, 208, 196, 255 ), up );
						else color = Mix( new Color32( 150, 142, 132, 255 ), new Color32( 82, 71, 60, 255 ), -up );
						if ( face != 4 && face != 5 )
						{
							var wallShade = 1f - 0.22f * ( u * u ) - 0.12f * ( 1f - MathF.Abs( up ) );
							color = new Color32( (byte)( color.r * wallShade ), (byte)( color.g * wallShade ), (byte)( color.b * wallShade ), 255 );
						}
					}
					else
					{
						var zenith = new Color32( 72, 128, 210, 255 );
						var horizon = new Color32( 178, 208, 235, 255 );
						var ground = new Color32( 84, 82, 78, 255 );
						if ( face == 4 ) color = zenith;
						else if ( face == 5 ) color = ground;
						else if ( up >= 0f ) color = Mix( horizon, zenith, up );
						else color = Mix( ground, horizon, 1f + up );
					}
					var offset = ( ( face * size + y ) * size + x ) * 4;
					data[offset] = color.r;
					data[offset + 1] = color.g;
					data[offset + 2] = color.b;
					data[offset + 3] = color.a;
				}
			}
		}
		var texture = Texture.CreateCube( size, size, ImageFormat.RGBA8888 )
			.WithName( room ? "towerunite/env_room" : "towerunite/env_sky" )
			.WithData( data )
			.Finish();
		return texture is { IsValid: true, IsError: false } ? texture : null;

		static Color32 Mix( Color32 a, Color32 b, float t )
		{
			t = Math.Clamp( t, 0f, 1f );
			return new Color32(
				(byte)( a.r + ( b.r - a.r ) * t ),
				(byte)( a.g + ( b.g - a.g ) * t ),
				(byte)( a.b + ( b.b - a.b ) * t ),
				255 );
		}
	}
}
