using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>Turns the game's material properties into inputs of warframe.shader.</summary>
internal static class MaterialBuilder
{
	static readonly Texture FlatNormal = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish();

	/// <summary>Used by the game for tints a material does not set.</summary>
	static readonly Vector3[] DefaultTints = [new( 0.35f ), new( 0.8f ), new( 0.1f ), new( 0.84f, 0.56f, 0.1f )];

	/// <summary>Returns null when the game has no such material.</summary>
	public static Material Create( WarframeMount host, string path )
	{
		if ( !host.PackagesBin.Contains( path ) ) return null;
		var data = new MaterialData( host.PackagesBin, path, ReadOwnProperties( host, path ) );
		var material = Material.Create( $"{host.Ident}{path}", "shaders/warframe.shader" );

		// Several maps can be packed in one texture. Separate maps replace its channels.
		var pack = data["PACKMAP"] == "PACK_MAP" || data.IsEnabled( "PACK_MAP" ) ? Find( "PackMap" ) : null;
		var color = data.IsEnabled( "DIFFUSE_MAP" ) ? Find( "DiffuseMap" ) : null;
		// Some characters have their colour apart, and the same channels for the rest of it.
		if ( color is not null ) pack ??= Find( "MacroPackMap" );
		var normal = data["NORMALS"] == "NORMAL_MAP" || data.IsEnabled( "NORMAL_MAP" ) ? Find( "NormalMap" ) : null;
		var detailing = data["DETAILING"];
		var baseTint = detailing is "TINT_COLOR" or "TINT_COLOR_BLEND" ? Color( "PS:TintColor", 0.5f ) : new Vector3( 0.5f );
		var tintMask = detailing == "TINT_MASK" ? Find( "TintMask" ) : null;
		var diffuseColor = Color( "PS:DiffuseColor", 0.75f );
		var packScale = Vector2.One;
		if ( color is null && pack is null )
		{
			// Other shaders name their maps differently, and blend layers by data in the vertices. Only the base layer is used.
			if ( Find( "CharacterTintMask" ) is { } characterMask )
			{
				// The colour comes from the tints alone, so start from the neutral value.
				tintMask = characterMask;
				baseTint = Color( "PS:BaseTintColor", 0.5f );
				diffuseColor = new Vector3( 0.5f );
				normal ??= Find( "NormalMap" );
			}
			else if ( Find( "UvOnePackMap" ) is { } architecturalPack )
			{
				pack = architecturalPack;
				baseTint = Color( "VS:BaseTintColor", 0.5f );
				normal ??= Find( "NormalMap" );
				if ( data.Vector( "PS:UvScale" ) is { } scale ) packScale = new Vector2( scale.x, scale.y );
			}
			else if ( data.IsEnabled( "LAYERS" ) )
			{
				var layer = new[] { "Red", "Green", "Blue" }.FirstOrDefault( x => Find( $"Layer_{x}_DiffuseMap" ) is not null || Find( $"Layer_{x}_PackMap" ) is not null );
				color = Find( $"Layer_{layer}_DiffuseMap" );
				pack = Find( $"Layer_{layer}_PackMap" );
				normal ??= Find( $"Layer_{layer}_NormalMap" );
			}
			else
			{
				color = Find( "DetailOnePackMapOne" ) ?? (data["DIFFUSE_MAP"] is null ? Find( "DiffuseMap" ) : null);
			}
		}
		Set( "Color", color );
		Set( "Pack", pack );
		Set( "Roughness", data.IsEnabled( "ROUGHNESS_MAP" ) ? Find( "RoughnessMap" ) : null );
		Set( "Specular", data.IsEnabled( "SPECULAR_MAP" ) ? Find( "SpecularMap" ) : null );
		Set( "Opacity", data.IsEnabled( "OPACITY" ) ? Find( "OpacityMap" ) : null );
		material.Set( "g_tNormal", normal ?? FlatNormal );
		material.Set( "g_vDiffuseColor", diffuseColor );
		material.Set( "g_vPackScale", packScale );
		material.Set( "g_flRoughnessValue", data.Vector( "PS:Roughness" )?.x ?? 0.5f );
		material.Set( "g_bSpecularIsMetalness", data.IsEnabled( "SPECULARMAP_IS_METALMAP" ) );

		// Tint masks are either a texture or the four quadrants of the pack map's alpha channel.
		bool packedTint = detailing is "TINT_MASK_PACK_MAP" or "TINT_MASK_PACK_MAP_BLEND" && pack is not null;
		material.Set( "g_vBaseTint", baseTint );
		material.Set( "g_tTintMask", tintMask ?? Texture.White );
		material.Set( "g_nTintSource", packedTint ? 2 : tintMask is not null ? 1 : 0 );
		for ( int i = 0; i < DefaultTints.Length; i++ ) material.Set( $"g_vTint{i}", ColorOr( $"PS:TintColor{i}", DefaultTints[i] ) );

		var emissive = data.IsEnabled( "EMISSIVE_MAP" ) || data.IsEnabled( "Emissive" ) ? Find( "EmissiveMap" ) : null;
		bool hasPattern = data.IsEnabled( "EMISSIVE_MASK" ) && data.Vector( "PS:EmissiveTintColorLo" ) is not null;
		bool twoColors = hasPattern || data["EMISSIVE_FX"] == "EMISSIVE_MULTI_TINT";
		var high = twoColors && data.Vector( "PS:EmissiveTintColorHi" ) is not null ? "PS:EmissiveTintColorHi" : "PS:EmissiveTintColor";
		Set( "Emissive", emissive );
		material.Set( "g_nEmissivePattern", hasPattern ? 2 : data["EMISSIVE_COMPRESSION"] == "EC_COMPONENT" ? 1 : 0 );
		material.Set( "g_vEmissiveHigh", Color( high, 1 ) );
		material.Set( "g_vEmissiveLow", Color( twoColors ? "PS:EmissiveTintColorLo" : high, 1 ) );
		material.Set( "g_flEmissiveScale", data.Vector( "PS:EmissiveMapAtten" )?.x ?? 1 );

		bool alphaTest = data.IsEnabled( "AlphaTest" );
		var blend = data["Blend"];
		material.SetFeature( "F_ALPHA_TEST", alphaTest ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", !alphaTest && blend is "BLEND_ALPHA" or "BLEND_PREMULT_ALPHA" ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE_BLEND", !alphaTest && blend == "BLEND_ADD" ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", data.IsEnabled( "DoubleSided" ) ? 1 : 0 );
		material.Set( "g_flAlphaTestReference", Math.Max( data.Vector( "AlphaTestValue" )?.x ?? 0.5f, 0.01f ) );
		return material;

		Texture Find( string slot ) => data.TexturePath( slot ) is { } texture && host.TextureHeaders.Contains( texture ) ? host.LoadTexture( texture ) : null;

		void Set( string name, Texture texture )
		{
			material.Set( $"g_t{name}", texture ?? Texture.White );
			material.Set( $"g_bHas{name}", texture is not null );
		}

		Vector3 Color( string key, float fallback ) => ColorOr( key, new Vector3( fallback ) );

		Vector3 ColorOr( string key, Vector3 fallback ) => data.Vector( key ) is { } value ? new Vector3( value.x, value.y, value.z ) : fallback;
	}

	static string ReadOwnProperties( WarframeMount host, string path )
	{
		var entry = host.ModelHeaders.Read( path );
		if ( entry.Length == 0 ) return "";
		var reader = new AssetReader( entry );
		return AssetHeader.Read( ref reader ).Attributes;
	}
}
