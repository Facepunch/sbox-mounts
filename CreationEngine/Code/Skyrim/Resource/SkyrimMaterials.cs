using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Describes materials that look the way Skyrim's do.
/// </summary>
static class SkyrimMaterials
{
	/// <summary>How much of a slope there is to the refraction of fire.</summary>
	const float FireSlope = 0.1f;

	public static MaterialDescription Describe( CreationMount host, SkyrimMaterial surface )
	{
		if ( surface.IsWater )
			return WorldMaterials.DescribeWater();
		if ( surface.Refracts )
			return DescribeRefraction( host, surface );

		// Nothing lit multiplies in a way that the lighting can be part of.
		bool unlit = surface.IsEffect || surface.Blend == NifBlend.Multiply;
		var material = new MaterialDescription( unlit ? "shaders/creation/effect.shader" : "shaders/creation/lighting.shader" );

		MaterialBuilder.SetBlend( material, surface );
		MaterialBuilder.SetAnimation( material, surface );

		material.Set( "g_bFogEnabled", true );
		material.Set( "g_flDecal", surface.IsDecal ? 1f : 0f );
		material.Set( "g_tColor", host.LoadTexture( surface.Color ) ?? MaterialTexture.White );

		if ( unlit )
			SetEffect( host, material, surface );
		else
			SetLighting( host, material, surface );
		return material;
	}

	static MaterialDescription DescribeRefraction( CreationMount host, SkyrimMaterial surface )
	{
		var material = new MaterialDescription( "shaders/creation/refraction.shader" );
		material.SetFeature( "F_RENDER_BACKFACES", surface.DoubleSided ? 1 : 0 );
		MaterialBuilder.SetAnimation( material, surface );

		material.Set( "g_tNormal", host.LoadTexture( surface.Normal ) ?? MaterialTexture.FlatNormal );
		material.Set( "g_flAlpha", surface.Alpha );
		material.Set( "g_flRefraction", surface.RefractionStrength );
		if ( (surface.ShaderFlags1 & SkyrimMaterial.Flags1.FireRefraction) != 0 )
			material.Set( "g_flMaxSlope", FireSlope );
		return material;
	}

	static void SetLighting( CreationMount host, MaterialDescription material, SkyrimMaterial surface )
	{
		material.UseLightProbe();

		bool tangentSpace = (surface.ShaderFlags1 & SkyrimMaterial.Flags1.ModelSpaceNormals) == 0;
		var normal = tangentSpace ? host.LoadTexture( surface.Normal ) : null;
		material.Set( "g_tNormal", normal ?? MaterialTexture.FlatNormal );

		// Screen space effects go by this even if there's no specular.
		material.Set( "g_flGlossiness", surface.Glossiness );
		bool specular = normal is not null && (surface.ShaderFlags1 & SkyrimMaterial.Flags1.Specular) != 0;
		material.Set( "g_flSpecularMap", specular ? 1f : 0f );
		if ( specular )
		{
			var specularColor = surface.SpecularColor;
			material.Set( "g_vSpecular", new Vector3( specularColor.r, specularColor.g, specularColor.b ) );
			material.Set( "g_flSpecularStrength", Math.Max( surface.SpecularStrength, 0 ) );
		}

		// A few name an ordinary texture by mistake.
		var environment = (surface.ShaderFlags1 & SkyrimMaterial.Flags1.EnvironmentMapping) != 0 ? host.LoadTexture( surface.Environment ) : null;
		if ( (surface.EnvironmentScale > 0 || surface.IsAnimated( NifChannel.EnvironmentScale )) && environment is { IsCubemap: true } )
		{
			material.Set( "g_tEnvironment", environment );
			// The normal map's alpha stands in for a mask that isn't there, even if there's no specular.
			var mask = host.LoadTexture( surface.EnvironmentMask );
			material.Set( "g_tReflection", mask ?? MaterialTexture.White );
			material.Set( "g_flReflectionFromSpecular", mask is null && normal is not null ? 1f : 0f );
			material.Set( "g_flReflectionMap", 1f );
			material.Set( "g_flReflection", surface.EnvironmentScale );
		}

		if ( surface.Tint != SkyrimTint.None )
		{
			material.Set( "g_flTint", (float)surface.Tint );
			material.Set( "g_vTint", new Vector3( surface.TintColor.r, surface.TintColor.g, surface.TintColor.b ) );
			material.Set( "g_tTint", host.LoadTexture( surface.FaceTint ) ?? MaterialTexture.White );
		}

		var glow = (surface.ShaderFlags2 & SkyrimMaterial.Flags2.GlowMap) != 0 ? host.LoadTexture( surface.Glow ) : null;
		material.Set( "g_tGlow", glow ?? MaterialTexture.White );
		material.Set( "g_flGlowMap", glow is not null ? 1f : 0f );
		if ( glow is not null || (surface.ShaderFlags1 & SkyrimMaterial.Flags1.OwnEmit) != 0 )
		{
			material.Set( "g_vEmission", new Vector3( surface.EmissiveColor.r, surface.EmissiveColor.g, surface.EmissiveColor.b ) );
			material.Set( "g_flBrightness", surface.EmissiveMultiple );
			material.Set( "g_flEmits", 1f );
		}
	}

	static void SetEffect( CreationMount host, MaterialDescription material, SkyrimMaterial surface )
	{
		material.SetFeature( "F_MULTIPLY", surface.Blend == NifBlend.Multiply ? 1 : 0 );
		if ( !surface.IsEffect )
			return;

		var color = surface.EmissiveColor;
		material.Set( "g_vTint", new Vector3( color.r, color.g, color.b ) );
		material.Set( "g_flBrightness", surface.EmissiveMultiple );

		if ( host.LoadTexture( surface.Greyscale ) is { } palette )
		{
			material.Set( "g_tPalette", palette );
			material.Set( "g_flPaletteColor", (surface.ShaderFlags1 & SkyrimMaterial.Flags1.GreyscaleToColor) != 0 ? 1f : 0f );
			material.Set( "g_flPaletteAlpha", (surface.ShaderFlags1 & SkyrimMaterial.Flags1.GreyscaleToAlpha) != 0 ? 1f : 0f );
		}

		if ( (surface.ShaderFlags1 & SkyrimMaterial.Flags1.UseFalloff) != 0 )
		{
			material.Set( "g_flUseFalloff", 1f );
			material.Set( "g_vFalloff", surface.Falloff );
		}
	}
}
