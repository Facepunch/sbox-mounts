namespace Unity.FallGuys;

/// <summary>
/// The environment material. Handles most other materials from the mount.
/// </summary>
internal static class FallGuyEnvMaterial
{
	static readonly string[] UnlitShaders = ["Unlit", "Particles", "GUI/", "UI/", "Sprites/", "TextMeshPro/", "LensFlare"];

	const float TransitionSpeed = 0.15f;
	const float BeltSpeed = 0.5f;

	public static Material Create( GameMount mount, string path, MaterialData data )
	{
		var shader = mount.ShaderName( data.Shader );
		if ( shader == "Skybox/Cubemap" || path.Contains( "Skybox" ) ) return CreateSky( mount, path, data );
		var material = Material.Create( path, "shaders/unity/fallguy_env.shader" );
		bool unlit = UnlitShaders.Any( s => shader.Contains( s, StringComparison.OrdinalIgnoreCase ) );
		bool additive = shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase )
			|| data.Float( "_DstBlend" ) == 1 || data.Float( "_DestinationBlend" ) == 1 ||
			data.Float( "_Transparency", 0 ) == 1.0f;
		bool translucent = additive || data.RenderQueue >= 3000 || shader.StartsWith( "Legacy Shaders/Particles" ) || shader.StartsWith( "Mobile/Particles" )
			|| data.Keywords.Overlaps( ["_SURFACE_TYPE_TRANSPARENT", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON"] );
		//bool water = path.Contains( "VFX_Water" );
		material.Set( "g_bUnlit", unlit );
		//material.Set( "g_bWater", water );
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", additive ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", !translucent && data.Keywords.Contains( "_ALPHATEST_ON" ) ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", unlit || data.Float( "_Cull", 2 ) == 0 ? 1 : 0 );

		var slot = data.Textures.ContainsKey( "_BaseMap" ) ? "_BaseMap" : "_MainTex";
		material.SetTexture( mount, "g_tColor", data, slot );
		material.SetTransform( data, slot );
		var color = data.Color( "_BaseColor", data.Color( "_Color", Color.White ) );
		if ( data.Colors.TryGetValue( "_TintColor", out var tint ) ) color = (tint * 2).WithAlpha( tint.a * 2 );
		material.Set( "g_vMainColor", color.ToLinear() );
		material.Set( "g_flAlphaTestReference", data.Float( "_Cutoff", 0.5f ) );
		material.Set( "g_flMetalness", data.Float( "_Metallic" ) );
		material.Set( "g_flRoughness", 1 - data.Float( "_Smoothness", data.Float( "_Glossiness", 0.5f ) ) );

		var normalSlot = data.Textures.ContainsKey( "_BumpMap" ) ? "_BumpMap" : "_NormalMap";
		if ( material.SetTexture( mount, "g_tNormal", data, normalSlot ) )
			material.Set( "g_flNormalStrength", normalSlot == "_BumpMap" ? data.Float( "_BumpScale", 1 ) : data.Float( "_NormalScale", 1 ) );

		bool hasMR = material.SetTexture( mount, "g_tMetallicRoughness", data, "_MetallicRoughness" );
		bool hasMS = !hasMR && material.SetTexture( mount, "g_tMetallicSmoothness", data, "_MetallicSmoothness" );
		material.Set( "g_bUseMetallicRoughness", hasMR );
		material.Set( "g_bUseMetallicSmoothness", hasMS );

		bool hasAlt = material.SetTexture( mount, "g_tAltColor", data, "_AltTex" );
		bool hasBetween = hasAlt && material.SetTexture( mount, "g_tBetweenColor", data, "_BetweenTex" );
		material.Set( "g_bAlternating", false );
		material.Set( "g_bHasBetween", hasBetween );
		if ( hasAlt )
		{
			material.SetTexture( mount, "g_tAltNormal", data, "_AltNormalMap" );
			material.SetTexture( mount, "g_tAltMetallicRoughness", data, "_AltMetallicRougness" );
			material.Set( "g_flTransitionSpeed", TransitionSpeed );
		}
		if ( hasBetween )
		{
			material.SetTexture( mount, "g_tBetweenNormal", data, "_BetweenNormalMap" );
			material.SetTexture( mount, "g_tBetweenMetallicRoughness", data, "_BetweenMetallicRougness" );
		}

		if ( data.Float( "_ReversibleToggle", -1 ) >= 0 )
		{
			material.Set( "g_vScrollSpeed", new Vector2( 0, BeltSpeed ) );
			material.Set( "g_vStartOffset", new Vector2( data.Float( "_StartOffsetU" ), data.Float( "_StartOffsetV" ) ) );
		}

		if ( data.Keywords.Contains( "_EMISSION" ) )
		{
			material.SetTexture( mount, "g_tEmission", data, "_EmissionMap" );
			material.Set( "g_vEmissionColor", data.Color( "_EmissionColor", Color.Black ).ToVector() );
		}

		material.Set( "g_bIsHolowall", path.Contains( "Holowall" ) );
		material.Set( "g_bIsZone", path.Contains( "GravityZone" ) || path.Contains( "_Lights_", StringComparison.OrdinalIgnoreCase ) );

		material.Set( "g_flColorUV", data.Float( "_UVSecAlbedo", 0f ) );
		material.Set( "g_flNormalUV", data.Float( "_UVSecNormalMap", 0f ) );
		material.Set( "g_flMetalUV", data.Float( "_UVSecMetallicSmoothness", 0f ) );

		return material;
	}

	static Material CreateSky( GameMount mount, string path, MaterialData data )
	{
		var material = Material.Create( path, "shaders/unity/fallguy_sky.shader" );
		var slot = data.Textures.ContainsKey( "_SkyTex" ) ? "_SkyTex" : "_MainTex";
		material.SetTexture( mount, "g_tSkyTexture", data, slot );
		if ( data.Textures.TryGetValue( slot, out var skyTexture ) )
		{
			material.Set( "g_vSkyScale", skyTexture.Scale );
		}
		// A tint of middle grey leaves the sky as it is.
		var tint = data.Color( "_Tint", new( 0.5f, 0.5f, 0.5f ) ).ToLinear();
		material.Set( "g_vExposure", new Vector3( tint.x, tint.y, tint.z ) * 4.59479f * data.Float( "_Exposure", 1 ) );

		var isGrayscale = data.Textures.ContainsKey( "_Noise" );
		var useNoise = isGrayscale || data.Textures.ContainsKey( "_NoiseTex" );
		var useStars = data.Textures.ContainsKey( "_StarsTex" );

		material.Set( "g_bGrayscaleSky", isGrayscale );
		material.Set( "g_bUseNoise", useNoise );
		material.Set( "g_bUseStars", useStars );

		if ( isGrayscale )
		{
			var sky = data.Color( "_SkyColor", new( 1f, 1f, 1f ) ).ToLinear();
			var horizon = data.Color( "_HorizonColor", new( 1f, 1f, 1f ) ).ToLinear();
			material.Set( "g_vSkyColor", new Vector3( sky.x, sky.y, sky.z ) );
			material.Set( "g_vHorizonColor", new Vector3( horizon.x, horizon.y, horizon.z ) );
			material.Set( "g_flGlowIntensity", data.Float( "_GlowIntensity", 0f ) );
		}

		if ( useNoise )
		{
			material.SetTexture( mount, "g_tNoiseTexture", data, isGrayscale ? "_Noise" : "_NoiseTex" );
			material.Set( "g_flAuroraDistort", data.Float( "_AuroraDistort", 0f ) );
			material.Set( "g_flAuroraIntensity", data.Float( "_AuroraIntensity", 1f ) );
			material.Set( "g_flNoiseFrequency", data.Float( "_NoiseFrequency", 1f ) );
			material.Set( "g_flAnimationSpeed", data.Float( "_AnimationSpeed", 1f ) );
			material.Set( "g_flNoiseGradientMultiplier", data.Float( "_NoiseGradientMultiplier", 1f ) );
		}

		if ( useStars )
		{
			material.SetTexture( mount, "g_tStarsTexture", data, "_StarsTex" );
			material.Set( "g_flStarsIntensity", data.Float( "_StarsIntensity", 1f ) );
			material.Set( "g_flStarsMaskMinValue", data.Float( "_StarsMaskMinValue", 0f ) );
			if ( data.Textures.TryGetValue( "_StarsTex", out var starsTexture ) )
			{
				material.Set( "g_vStarsScale", starsTexture.Scale );
			}
		}

		return material;
	}

	/// <summary>Returns whether the slot has a texture. Without one it's white, like in the game, as it would be black otherwise.</summary>
	public static bool SetTexture( this Material material, GameMount mount, string name, MaterialData data, string slot )
	{
		var texture = mount.LoadTexture( data.Texture( slot ) );
		material.Set( name, texture ?? Texture.White );
		return texture is not null;
	}

	public static void SetTransform( this Material material, MaterialData data, string slot )
	{
		if ( data.Textures.TryGetValue( slot, out var texture ) )
			material.Set( "g_vTexCoordTransform", new Vector4( texture.Scale.x, texture.Scale.y, texture.Offset.x, texture.Offset.y ) );
	}

	/// <summary>Colours are stored as they look in the editor. Only those that can be brighter than white are linear.</summary>
	public static Vector4 ToLinear( this Color color )
	{
		static float Linear( float c ) => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
		return new( Linear( color.r ), Linear( color.g ), Linear( color.b ), color.a );
	}

	public static Vector3 ToVector( this Color color ) => new( color.r, color.g, color.b );
}

/// <summary>
/// The main character material. Handles patterns, colors, and costume masks.
/// </summary>
internal static class FallGuyMaterial
{
	public static Material Create( GameMount mount, string path, MaterialData data )
	{
		var shader = mount.ShaderName( data.Shader );
		var material = Material.Create( path, "shaders/unity/fallguy_shader.shader" );

		bool unlit = shader.Contains( "Unlit", StringComparison.OrdinalIgnoreCase );
		bool additive = shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase ) || data.Float( "_DstBlend" ) == 1;
		bool translucent = additive || data.RenderQueue >= 3000
			|| data.Keywords.Overlaps( ["_SURFACE_TYPE_TRANSPARENT", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON"] );

		material.Set( "g_bUnlit", unlit );
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", additive ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", !translucent && data.Keywords.Contains( "_ALPHATEST_ON" ) ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", unlit || data.Float( "_Cull", 2 ) == 0 ? 1 : 0 );

		var colorSlot = data.Textures.ContainsKey( "_BaseMap" ) ? "_BaseMap" : "_MainTex";
		material.SetTexture( mount, "g_tColor", data, colorSlot );
		material.SetTransform( data, colorSlot );

		var baseColor = data.Color( "_BaseColor", data.Color( "_Color", Color.White ) );
		if ( data.Colors.TryGetValue( "_TintColor", out var tint ) )
			baseColor = (tint * 2).WithAlpha( tint.a * 2 );
		material.Set( "g_vMainColor", baseColor.ToLinear() );
		material.Set( "g_flAlphaTestReference", data.Float( "_Cutoff", 0.5f ) );

		var faceplateColor = data.Color( "_FaceColor", Color.White );
		material.Set( "g_vFaceplateColor", faceplateColor.ToLinear() );

		var eyeColor = data.Color( "_EyeColor", Color.Black );
		material.Set( "g_vEyeColor", eyeColor.ToLinear() );

		if ( data.Textures.ContainsKey( "_MetallicRoughness" ) )
		{
			material.SetTexture( mount, "g_tMetallicRoughness", data, "_MetallicRoughness" );
			material.Set( "g_bUseMetallicRoughness", true );
			material.Set( "g_bInvertRoughness", false );
		}
		else if ( data.Textures.ContainsKey( "_MetallicSmoothness" ) )
		{
			material.SetTexture( mount, "g_tMetallicRoughness", data, "_MetallicSmoothness" );
			material.Set( "g_bUseMetallicRoughness", true );
			material.Set( "g_bInvertRoughness", true );
		}
		else
		{
			material.Set( "g_bUseMetallicRoughness", false );
			material.Set( "g_bInvertRoughness", false );
			material.Set( "g_flMetalness", data.Float( "_Metallic" ) );
			material.Set( "g_flRoughness", 1 - data.Float( "_Smoothness", data.Float( "_Glossiness", 0.5f ) ) );
		}

		bool hasMasks = data.Textures.ContainsKey( "_BodyMask" )
		|| data.Textures.ContainsKey( "_CostumeMaskBottom" )
		|| data.Textures.ContainsKey( "_CostumeMaskTop" )
		|| data.Textures.ContainsKey( "_FaceMap" )
		|| data.Textures.ContainsKey( "_SkinPattern" );

		if ( hasMasks )
		{
			material.SetFeature( "F_USE_MASKS", 1 );
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_bUseMasks", true );

			material.SetTexture( mount, "g_tHideMaskUpper", data, "_CostumeMaskTop" );
			material.SetTexture( mount, "g_tHideMaskLower", data, "_CostumeMaskBottom" );

			material.SetTextureOrDefault( mount, "g_tPatternMask", data, "_SkinPattern", Texture.Black );
			material.SetTextureOrDefault( mount, "g_tFaceEyesMask", data, "_BodyMask", Texture.Black );
		}

		material.Set( "g_flRoughnessRange", data.Float( "_RoughnessRange", 1f ) );

		var normalSlot = data.Textures.ContainsKey( "_NormalMap" ) ? "_NormalMap" : "_BumpMap";
		if ( material.SetTexture( mount, "g_tNormal", data, normalSlot ) )
			material.Set( "g_flNormalStrength", data.Float( "_BumpScale", 1f ) );

		var emissionColor = data.Color( "_EmissionColor", Color.Black );
		float emissivePower = data.Float( "_EmissivePower", 1f );
		bool hasEmission = data.Keywords.Contains( "_EMISSION" ) || data.Textures.ContainsKey( "_EmissionMap" );
		if ( hasEmission )
		{
			if ( hasEmission && data.Textures.ContainsKey( "_EmissionMap" ) )
			{
				material.SetTexture( mount, "g_tEmission", data, "_EmissionMap" );
			}
			else
			{
				material.Set( "g_tEmission", Texture.Black );
			}
			material.SetTexture( mount, "g_tEmission", data, "_EmissionMap" );
			material.Set( "g_vEmissionColor", emissionColor.ToVector() * emissivePower );
			material.Set( "g_fEmissionMin", data.Float( "_EmissionMin", 0f ) );
			material.Set( "g_flEmissionMax", data.Float( "_EmissionMax", 999f ) );
		}

		material.Set( "g_vRimColor", data.Color( "_RimColor", Color.Black ).ToVector() );
		material.Set( "g_flRimPower", data.Float( "_RimPower", 3f ) );

		bool useScrolling = MathF.Abs( data.Float( "_UseScrollingTex", 0f ) ) > 0.5f && data.Textures.ContainsKey( "_ScrollingTex" );
		material.Set( "g_bUseScrollingTex", useScrolling );
		if ( useScrolling )
			material.SetTexture( mount, "g_tScrollingTex", data, "_ScrollingTex" );

		return material;
	}

	public static bool SetTextureOrDefault( this Material material, GameMount mount, string name, MaterialData data, string slot, Texture fallback )
	{
		var texture = mount.LoadTexture( data.Texture( slot ) );
		material.Set( name, texture ?? fallback );
		return texture is not null;
	}

}

/// <summary>
/// Costume material. Colorizable and handles some of the rim features.
/// </summary>
internal static class FallGuyCostumeMaterial
{
	public static Material Create( GameMount mount, string path, MaterialData data )
	{
		var shader = mount.ShaderName( data.Shader );
		var material = Material.Create( path, "shaders/unity/fallguy_costume.shader" );

		bool unlit = shader.Contains( "Unlit", StringComparison.OrdinalIgnoreCase );
		bool additive = shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase ) || data.Float( "_DstBlend" ) == 1;
		bool translucent = additive || data.RenderQueue >= 3000
			|| data.Keywords.Overlaps( ["_SURFACE_TYPE_TRANSPARENT", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON"] );

		material.Set( "g_bUnlit", unlit );
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", additive ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", !translucent && data.Keywords.Contains( "_ALPHATEST_ON" ) ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", unlit || data.Float( "_Cull", 2 ) == 0 ? 1 : 0 );

		var colorSlot = data.Textures.ContainsKey( "_BaseMap" ) ? "_BaseMap" : "_MainTex";
		material.SetTexture( mount, "g_tColor", data, colorSlot );
		material.SetTransform( data, colorSlot );

		var baseColor = data.Color( "_BaseColor", data.Color( "_Color", Color.White ) );
		if ( data.Colors.TryGetValue( "_TintColor", out var tint ) )
			baseColor = (tint * 2).WithAlpha( tint.a * 2 );
		material.Set( "g_vMainColor", baseColor.ToLinear() );
		material.Set( "g_flAlphaTestReference", data.Float( "_Cutoff", 0.5f ) );

		var teamColor = data.Color( "_TeamColor", Color.White );
		material.Set( "g_vTeamColor", teamColor.ToLinear() );

		if ( data.Textures.ContainsKey( "_MetallicRoughness" ) )
		{
			material.SetTexture( mount, "g_tMetallicRoughness", data, "_MetallicRoughness" );
			material.Set( "g_bUseMetallicRoughness", true );
			material.Set( "g_bInvertRoughness", false );
		}
		else if ( data.Textures.ContainsKey( "_MetallicSmoothness" ) )
		{
			material.SetTexture( mount, "g_tMetallicRoughness", data, "_MetallicSmoothness" );
			material.Set( "g_bUseMetallicRoughness", true );
			material.Set( "g_bInvertRoughness", true );
		}
		else
		{
			material.Set( "g_bUseMetallicRoughness", false );
			material.Set( "g_bInvertRoughness", false );
			material.Set( "g_flMetalness", data.Float( "_Metallic" ) );
			material.Set( "g_flRoughness", 1 - data.Float( "_Smoothness", data.Float( "_Glossiness", 0.5f ) ) );
		}

		material.Set( "g_flRoughnessRange", data.Float( "_RoughnessRange", 1f ) );

		var normalSlot = data.Textures.ContainsKey( "_NormalMap" ) ? "_NormalMap" : "_BumpMap";
		if ( material.SetTexture( mount, "g_tNormal", data, normalSlot ) )
			material.Set( "g_flNormalStrength", data.Float( "_BumpScale", 1f ) );

		var emissionColor = data.Color( "_EmissionColor", Color.Black );
		float emissivePower = data.Float( "_EmissivePower", 1f );
		bool hasEmission = data.Keywords.Contains( "_EMISSION" ) || data.Textures.ContainsKey( "_EmissionMap" );
		if ( hasEmission )
		{
			if ( hasEmission && data.Textures.ContainsKey( "_EmissionMap" ) )
			{
				material.SetTexture( mount, "g_tEmission", data, "_EmissionMap" );
			}
			else
			{
				material.Set( "g_tEmission", Texture.Black );
			}
			material.SetTexture( mount, "g_tEmission", data, "_EmissionMap" );
			material.Set( "g_vEmissionColor", emissionColor.ToVector() * emissivePower );
			material.Set( "g_fEmissionMin", data.Float( "_EmissionMin", 0f ) );
			material.Set( "g_flEmissionMax", data.Float( "_EmissionMax", 999f ) );
		}

		material.Set( "g_vRimColor", data.Color( "_RimColor", Color.Black ).ToVector() );
		material.Set( "g_flRimPower", data.Float( "_RimPower", 3f ) );

		bool useScrolling = MathF.Abs( data.Float( "_UseScrollingTex", 0f ) ) > 0.5f && data.Textures.ContainsKey( "_ScrollingTex" );
		material.Set( "g_bUseScrollingTex", useScrolling );
		if ( useScrolling )
			material.SetTexture( mount, "g_tScrollingTex", data, "_ScrollingTex" );

		return material;
	}
}
