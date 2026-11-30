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
		var normal = host.LoadTexture( surface.Normal );
		material.Set( "g_tNormal", normal ?? (tangentSpace ? MaterialTexture.FlatNormal : MaterialTexture.UpNormal) );
		var specularMap = host.LoadTexture( surface.Specular );

		SetSpecial( host, material, surface, tangentSpace ? null : specularMap ?? MaterialTexture.Black );

		// Screen space effects go by this even if there's no specular.
		material.Set( "g_flGlossiness", surface.Glossiness );
		bool specular = (tangentSpace ? normal : specularMap) is not null && (surface.ShaderFlags1 & SkyrimMaterial.Flags1.Specular) != 0;
		material.Set( "g_flSpecularMap", specular ? 1f : 0f );
		if ( specular )
		{
			var specularColor = surface.SpecularColor;
			material.Set( "g_vSpecular", new Vector3( specularColor.r, specularColor.g, specularColor.b ) );
			material.Set( "g_flSpecularStrength", Math.Max( surface.SpecularStrength, 0 ) );
		}

		// A few name an ordinary texture by mistake.
		var environment = surface.Reflects ? host.LoadTexture( surface.Environment ) : null;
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

	/// <summary>
	/// What only some lit surfaces have to them, which the rest don't pay for.
	/// </summary>
	/// <param name="host">What has the textures.</param>
	/// <param name="material">The material.</param>
	/// <param name="surface">The surface.</param>
	/// <param name="modelSpecular">The highlights that go along with model space normals, or null if it doesn't have those.</param>
	static void SetSpecial( CreationMount host, MaterialDescription material, SkyrimMaterial surface, MaterialTexture modelSpecular )
	{
		bool Has1( SkyrimMaterial.Flags1 flag ) => (surface.ShaderFlags1 & flag) != 0;
		bool Has2( SkyrimMaterial.Flags2 flag ) => (surface.ShaderFlags2 & flag) != 0;

		bool isSoft = Has2( SkyrimMaterial.Flags2.SoftLighting ), hasRim = Has2( SkyrimMaterial.Flags2.RimLighting );
		var through = isSoft || hasRim ? host.LoadTexture( surface.Glow ) : null;
		var back = Has2( SkyrimMaterial.Flags2.BackLighting ) ? host.LoadTexture( surface.Specular ) : null;
		var detail = host.LoadTexture( surface.Detail );
		var inner = host.LoadTexture( surface.Inner );
		bool hasStrands = Has2( SkyrimMaterial.Flags2.AnisotropicLighting ) && Has1( SkyrimMaterial.Flags1.Specular );
		bool isSpecial = modelSpecular is not null || through is not null || back is not null || detail is not null || inner is not null
			|| hasStrands || surface.IsEye;

		material.SetFeature( "F_SPECIAL", isSpecial ? 1 : 0 );
		SetProjection( host, material, surface.Projection );
		if ( !isSpecial )
			return;

		material.Set( "g_flModelSpace", modelSpecular is not null ? 1f : 0f );
		material.Set( "g_tSpecular", modelSpecular ?? back ?? MaterialTexture.Black );
		material.Set( "g_flBack", back is not null ? 1f : 0f );
		material.Set( "g_flEye", surface.IsEye ? 1f : 0f );
		material.Set( "g_flStrands", hasStrands ? 1f : 0f );

		material.Set( "g_tThrough", through ?? MaterialTexture.Black );
		// Nothing wraps as little as this.
		material.Set( "g_flSoftness", through is not null && isSoft ? Math.Max( surface.Softness, 0 ) : -1f );
		material.Set( "g_flRim", through is not null && hasRim ? Math.Max( surface.RimPower, 0.01f ) : 0f );

		material.Set( "g_tDetail", detail ?? MaterialTexture.White );
		material.Set( "g_flDetail", detail is not null ? 1f : 0f );

		material.Set( "g_tInner", inner ?? MaterialTexture.White );
		material.Set( "g_flInner", inner is not null ? 1f : 0f );
		material.Set( "g_vInner", surface.InnerLayer );
	}

	static void SetProjection( CreationMount host, MaterialDescription material, SkyrimProjection projection )
	{
		var cover = projection?.Cover;
		material.SetFeature( "F_PROJECTED", projection is not null && cover is null ? 1 : 0 );
		material.SetFeature( "F_COVERED", cover is not null ? 1 : 0 );
		if ( projection is null )
			return;

		material.Set( "g_tProjection", host.LoadTexture( projection.Textures.First() ) ?? MaterialTexture.White );
		material.Set( "g_tProjectionNoise", host.LoadTexture( SkyrimProjection.NoiseTexture ) ?? MaterialTexture.White );
		material.Set( "g_vProjection", new Vector3( projection.Noise, projection.Threshold, projection.Scale / host.Units.Scale ) );
		if ( cover is not null )
			SetCover( host, material, cover );
		else
			material.Set( "g_vProjectionColor", new Vector3( projection.Color.r, projection.Color.g, projection.Color.b ) );
	}

	static void SetCover( CreationMount host, MaterialDescription material, SkyrimCover cover )
	{
		var (u, v) = cover.Axes;
		material.Set( "g_vCoverDirection", Units.ToDirection( cover.Direction ) );
		material.Set( "g_vCoverU", Units.ToDirection( u ) );
		material.Set( "g_vCoverV", Units.ToDirection( v ) );
		material.Set( "g_flCoverScale", cover.Scale / host.Units.Scale );
		material.Set( "g_flCoverRelief", cover.Relief );

		var surface = cover.Material;
		material.Set( "g_flCoverGlossiness", Math.Max( surface.Glossiness, 1 ) );
		if ( (surface.ShaderFlags1 & SkyrimMaterial.Flags1.Specular) != 0 )
		{
			var color = surface.SpecularColor;
			material.Set( "g_vCoverSpecular", new Vector3( color.r, color.g, color.b ) * Math.Max( surface.SpecularStrength, 0 ) );

			// Sparkles come from the blue of a texture that has none but white, read at three scales. All that's left of them
			// is how far from a reflection of the light they're seen.
			const float visible = 0.5f, count = 3;
			float strength = count * surface.Sparkles.z;
			if ( strength > visible && surface.Sparkles.w > 0 )
				material.Set( "g_flCoverGlint", MathF.Pow( visible / strength, 1 / surface.Sparkles.w ) );
		}
		if ( (surface.ShaderFlags1 & SkyrimMaterial.Flags1.OwnEmit) != 0 )
		{
			var color = surface.EmissiveColor;
			material.Set( "g_vCoverEmission", new Vector3( color.r, color.g, color.b ) * Math.Max( surface.EmissiveMultiple, 0 ) );
		}
	}

	static void SetEffect( CreationMount host, MaterialDescription material, SkyrimMaterial surface )
	{
		material.SetFeature( "F_MULTIPLY", surface.Blend == NifBlend.Multiply ? 1 : 0 );
		bool isLit = surface.IsEffect && surface.LightingInfluence > 0;
		material.SetFeature( "F_LIT", isLit ? 1 : 0 );
		if ( !surface.IsEffect )
			return;

		if ( isLit )
			material.Set( "g_flLit", surface.LightingInfluence );
		material.Set( "g_flFade", surface.FadeDepth > 0 ? 1 / (surface.FadeDepth * host.Units.Scale) : 0f );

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
