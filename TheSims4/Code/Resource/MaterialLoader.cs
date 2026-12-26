using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Builds a Sandbox material on the standard shader from one resolved MATD:
/// diffuse -> g_tColor, normal -> g_tNormal, Packing=2 (generic: tangent-space normal in RG,
/// opacity in diffuse alpha). Feature/parameter classification (alpha-test threshold and MATD
/// UseDiffuseForAlphaTest / AlphaMaskThreshold flags, glass/translucency, foliage two-sidedness,
/// emissive maps, diffuse tint, normal strength) follows the Sims4Mount fork by TheDimin
/// (@TheDimin, https://github.com/TheDimin/sbox-public/tree/Sims4Mount/engine/Mounting/Sandbox.Mounting.Sims4),
/// mapped onto the built-in standard shader.
/// Textures are derived children ("diffuse.vtex", "normal.vtex", "specular.vtex",
/// "alpha.vtex", "emissive.vtex") resolved lazily via ResolveChild.</summary>
public sealed class MaterialLoader( ResolvedMaterial material ) : ResourceLoader<TheSims4Mount>
{
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		return name switch
		{
			"diffuse.vtex" when material.Diffuse is { } diffuse => new TextureLoader( diffuse ),
			"normal.vtex" when material.Normal is { } normal => new TextureLoader( normal ),
			"specular.vtex" when material.Specular is { } specular => new TextureLoader( specular ),
			"alpha.vtex" when material.Alpha is { } alpha => new TextureLoader( alpha ),
			"emissive.vtex" when material.Emissive is { } emissive => new TextureLoader( emissive ),
			_ => null,
		};
	}

	protected override object Load()
	{
		if ( material.Definition == null ) return null;
		var result = Material.Create( Path, "shaders/standard.shader" );
		if ( result == null ) return null;

		float maskThreshold = material.AlphaMaskThreshold ?? 0f;
		bool needsAlphaTest = material.Alpha != null
			|| material.UseDiffuseForAlphaTest
			|| maskThreshold > 0f
			|| ShaderNames.AlphaTest.Contains( material.ShaderHash );
		bool isTranslucent = ShaderNames.Translucent.Contains( material.ShaderHash );
		bool isTwoSided = isTranslucent || ShaderNames.TwoSided.Contains( material.ShaderHash );

		result.Set( "Packing", 2 );

		if ( needsAlphaTest )
		{
			result.SetFeature( "F_ALPHA_TEST", 1 );
			float threshold = maskThreshold > 1f ? maskThreshold / 255f : maskThreshold;
			if ( threshold > 0f )
				result.Set( "g_flAlphaTestReference", Math.Clamp( threshold, 0.01f, 0.99f ) );
		}
		if ( material.UseDiffuseForAlphaTest )
			result.SetFeature( "F_ALPHA_TEST", 1 );

		if ( isTranslucent )
		{
			result.SetFeature( "F_TRANSLUCENT", 1 );
			float opacity = material.Transparency is { } t && t > 0f ? Math.Clamp( t, 0f, 1f ) : 0.15f;
			result.Set( "g_flOpacityScale", opacity );
		}

		if ( isTwoSided )
			result.SetFeature( "F_RENDER_BACKFACES", 1 );

		if ( material.Emissive != null )
		{
			result.SetFeature( "F_SELF_ILLUM", 1 );
			SetTexture( result, "g_tSelfIllumMask", "emissive.vtex" );
			result.Set( "g_flSelfIllumScale", Math.Clamp( material.EmissiveScale ?? 1f, 0f, 16f ) );
		}

		if ( material.Diffuse != null ) SetTexture( result, "g_tColor", "diffuse.vtex" );
		if ( material.Normal != null )
		{
			SetTexture( result, "g_tNormal", "normal.vtex" );
			if ( material.NormalScale is { } ns )
				result.Set( "g_flNormalMapScaleFactor", Math.Clamp( ns, 0f, 1f ) );
		}

		if ( material.DiffuseTint is { Length: >= 3 } tint )
			result.Set( "g_vColorTint", new Vector3( tint[0], tint[1], tint[2] ) );

		return result;
	}

	void SetTexture( Material target, string param, string childName )
	{
		var texture = Texture.Load( $"{Path}/{childName}" );
		if ( texture is { IsError: false } )
			target.Set( param, texture );
	}
}
