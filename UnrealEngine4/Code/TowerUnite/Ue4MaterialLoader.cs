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
		var material = Material.Create( Path, "shaders/towerunite/pbr.shader" );
		if ( material == null ) return null;

		_ = LoadTexture( description.ColorTexture, "UseColorMap", "g_tColor" );
		_ = LoadTexture( description.NormalTexture, "UseNormalMap", "g_tNormal" );
		_ = LoadTexture( description.EmissiveTexture, "UseEmissiveMap", "g_tEmissive" );
		_ = LoadTexture( description.OpacityTexture, "UseOpacityMap", "g_tOpacity" );

		if ( description.UseAlphaTest ) material.SetFeature( "UseAlphaTest", 1 );
		if ( description.UseTranslucent ) material.SetFeature( "UseTranslucent", 1 );
		if ( description.UseAdditiveBlend ) material.SetFeature( "UseAdditiveBlend", 1 );
		if ( description.UseTwoSided ) material.SetFeature( "UseTwoSided", 1 );
		if ( description.UseUnlit ) material.SetFeature( "Unlit", 1 );

		material.Set( "g_vColorTint", new Vector3( description.ColorTint.X, description.ColorTint.Y, description.ColorTint.Z ) );
		material.Set( "g_vEmissiveColor", new Vector3( description.EmissiveColor.X, description.EmissiveColor.Y, description.EmissiveColor.Z ) );
		material.Set( "g_flEmissiveScale", description.EmissiveScale );
		material.Set( "g_flRoughness", description.Roughness );
		material.Set( "g_flMetalness", description.Metallic );
		material.Set( "g_flAlphaCutoff", description.Cutoff );
		material.Set( "g_flOpacity", description.Opacity );
		return material;

		Texture? LoadTexture( string? texturePackage, string feature, string parameter )
		{
			if ( string.IsNullOrEmpty( texturePackage ) ) return null;
			try
			{
				var texture = Texture.Load( Host.TextureResourcePath( texturePackage ) );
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
}
