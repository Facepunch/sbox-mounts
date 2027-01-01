namespace UnrealEngine5.Palworld;

internal sealed partial class MaterialInstance
{
	void Crystal()
	{
		var normal = Map( "Detail Normal", "DetailNormal" );
		if ( normal is not null )
		{
			material.Set( "g_tDetailNormal", normal );
			material.Set( "g_vDetailScale", UV( "DetailNormal UV Scale", Scalar( "Detail Normal Tiling", 1 ) ) );
			material.Set( "g_flDetailStrength", Scalar( "Normal Blend", Scalar( "Detail Normal Intensity", 1 ) ) );
		}

		if ( data.Master == "M_PalLit_Crystal" )
		{
			if ( Map( "Detail Diffuse" ) is { } detail )
			{
				material.Set( "g_tDetailColor", detail );
				material.Set( "g_flDiffuseBlend", Scalar( "Diffuse Blend" ) );
			}
			material.Set( "g_tThickness", Map( "Opacity Texture" ) ?? Texture.White );
			material.Set( "g_flEmissionContrast", Scalar( "Emissive Contrast", 1 ) );
			material.Set( "g_vGlow", RGB( "Emmisive_" ) * Scalar( "Emmi Intensity" ) );
			return;
		}

		if ( data.Master is "M_IceCool" or "M_IceCool_Top" )
		{
			material.Set( "g_nCrystalType", 2 );
			material.Set( "g_vFogColor", RGB( "FogColor" ) );
			material.Set( "g_flFogDensity", Scalar( "FogDensity" ) );
			material.Set( "g_tCracks", Map( "CracksSDFTexture" ) ?? Texture.Black );
			material.Set( "g_vCrackScale", new Vector2( 1, Scalar( "CracksHeight" ) ) );
			material.Set( "g_vCrackColor", RGB( "CracksColor" ) );
			material.Set( "g_vRim", RGB( "LightColor" ) );
			material.Set( "g_flRimPower", 5f );
			return;
		}

		var strength = Scalar( "Emissive Master Intensity", 1 );
		material.Set( "g_nCrystalType", 1 );
		material.Set( "g_tCrystalMask", Map( "Mask Map" ) ?? Texture.White );
		material.Set( "g_flMaskTiling", Scalar( "Mask Map Tiling", 1 ) );
		material.Set( "g_flRimPosition", Scalar( "Rim Light Position" ) );
		material.Set( "g_vBaseIntensity", new Vector2( Scalar( "Base Bottom Base Color Intensity", 1 ), Scalar( "Base Top Base Color Intensity", 1 ) ) );
		material.Set( "g_tInterior", Map( "Base Parallax Map" ) ?? Texture.Black );
		material.Set( "g_tCloud", Map( "Crystal Cloud / Animation Mask" ) ?? Texture.Black );
		material.Set( "g_tBubbles", Map( "Bubbles Map" ) ?? Texture.Black );
		material.Set( "g_tCracks", Map( "Cracks Map" ) ?? Texture.Black );
		material.Set( "g_vInteriorScale", new Vector2( Scalar( "Base Map Tiling", 1 ), Scalar( "Base Height Ratio" ) ) );
		material.Set( "g_vBubbleScale", new Vector2( Scalar( "Bubbles Map Tiling", 1 ), Scalar( "Bubbles Intensity" ) ) );
		material.Set( "g_vCrackScale", new Vector2( Scalar( "Cracks Map Tiling", 1 ), Scalar( "Cracks Height Ratio" ) ) );
		material.Set( "g_vCrackColor", RGB( "Cracks Emissive Color" ) * Scalar( "Cracks Intensity" ) * strength );
		material.Set( "g_vTopGlow", RGB( "Base Top Emissive Color" ) * Scalar( "Base Top Emissive Intensity" ) * strength );
		material.Set( "g_vBottomGlow", RGB( "Base Bottom Emissive Color" ) * Scalar( "Base Bottom Emissive Intensity" ) * strength );
		material.Set( "g_vGlow", RGB( "Emissive Color" ) * Scalar( "Emissive Map Color Intensity" ) * strength );
		material.Set( "g_vCloudSpeed", new Vector2( Scalar( "Cloud Speed Green Channel" ), Scalar( "Cloud Speed Offset Green Channel" ) ) );
		material.Set( "g_vRim", RGB( "Rim Light Color" ) * Scalar( "Rim Light Intensity" ) * strength );
		material.Set( "g_flRimPower", Scalar( "Rim Light Falloff", 1 ) );
	}

	void Impostor()
	{
		ColorMap( Map( out var srgb, "BaseColor" ), srgb );
		material.Set( "g_tNormal", Map( "Normal" ) ?? Texture.White );
		material.Set( "g_vPivot", Offset( "Pivot Offset" ) );
		material.Set( "g_flSize", Scalar( "Default Mesh Size" ) / 2.54f );
		material.Set( "g_flFrames", Scalar( "FramesXY" ) );
		material.Set( "g_vTint", RGB( "Hue", 1 ) * Scalar( "Value", 1 ) );
		material.Set( "g_flRoughness", Scalar( "Roughness", 0.75f ) );
	}

	void Effect()
	{
		if ( data.Master is "M_Aurora" or "M_AuroraBottom" )
		{
			bool bottom = data.Master == "M_AuroraBottom";
			material.Set( "g_nEffect", 5 );
			material.Set( "g_tMain", DefaultMap( bottom ? "_Bottom_O" : "_Aurora_O" ) ?? Texture.White );
			material.Set( "g_tNoise", DefaultMap( bottom ? "_Shimmer_Bottom" : "_Shimmer" ) ?? Texture.White );
			material.Set( "g_tDissolve", DefaultMap( "_Grad" ) ?? Texture.White );
			material.Set( "g_vMainScale", Vector2.One );
			material.Set( "g_vNoiseScale", Vector2.One );
			material.Set( "g_vColor1", RGB( "ColorTop", 1 ) * Scalar( "Intensity", 1 ) );
			return;
		}

		int effect = data.Master switch
		{
			"M_Pal_Dream" => 1,
			"M_Pal_Twinkle" => 2,
			"M_Pal_Manticore_Fire" => 3,
			"M_VFX_Env_WaterFall" => 4,
			_ => 0
		};
		var main = Map( "MainTex", "Texture01" ) ?? (effect == 1 ? DefaultMap( "_Extra" ) : DefaultMap( "_Noise50" ));
		var noise = Map( "NoiseTex", "Texture02" ) ?? DefaultMap( "_water02" ) ?? main;
		material.Set( "g_nEffect", effect );
		material.Set( "g_tMain", main ?? noise ?? Texture.White );
		material.Set( "g_tNoise", noise ?? Texture.White );
		material.Set( "g_flTimeScale", Scalar( "TimeScale", 1 ) );
		material.Set( "g_vColor1", RGB( "Color1", Vector( "Color01", Vector( "Color", 1 ) ) ) );
		material.Set( "g_vColor2", RGB( "Color2", Vector( "Color02", 1 ) ) );
		material.Set( "g_vColor3", RGB( "Color3" ) );
		material.Set( "g_vRimColor", RGB( "FresnelColor" ) );
		material.Set( "g_flRimPower", Scalar( "rgbFresnelPower", Scalar( "fresnelPower", 5 ) ) );
		material.Set( "g_flStepSize", Scalar( "Step", 0.1f ) );
		if ( effect is 3 or 4 )
		{
			material.Set( "g_tDistortion", Map( "TextureDistortion" ) ?? Texture.Black );
			material.Set( "g_tDissolve", Map( "TextureDissolve" ) ?? Texture.White );
			material.Set( "g_vMainScale", new Vector2( Scalar( "TilingU_01", 1 ), Scalar( "TilingV_01", 1 ) ) );
			material.Set( "g_vNoiseScale", new Vector2( Scalar( "TilingU_02", Scalar( "TillingU_02", 1 ) ), Scalar( "TilingV_02", Scalar( "TillingV_02", 1 ) ) ) );
			material.Set( "g_vMainSpeed", new Vector2( Scalar( "ScrollingU_01" ), Scalar( "ScrollingV_01" ) ) );
			material.Set( "g_vNoiseSpeed", new Vector2( Scalar( "ScrollingU_02" ), Scalar( "ScrollingV_02", Scalar( "Scrolling02_V" ) ) ) );
			if ( effect == 4 )
			{
				material.Set( "g_vRange", new Vector2( Scalar( "RGBMin" ), Scalar( "RGBMax", 1 ) ) );
				material.Set( "g_vAlpha", new Vector2( Scalar( "RGBMaskMin" ), Scalar( "RGBMaskMax", 1 ) ) );
				return;
			}
			material.Set( "g_vDistortionScale", new Vector2( Scalar( "DistortionTilingU", 1 ), Scalar( "DistortionTilingV", 1 ) ) );
			material.Set( "g_vDistortionSpeed", new Vector2( Scalar( "DistortionScrollingU" ), Scalar( "DistortionScrollingV" ) ) );
			material.Set( "g_vDistortionAmount", new Vector2( Scalar( "DistortionScaleU_01" ), Scalar( "DistortionScaleV_01" ) ) );
			material.Set( "g_vMaskScale", new Vector2( Scalar( "MaskScaleU", 1 ), Scalar( "MaskScaleV", 1 ) ) );
			return;
		}
		material.Set( "g_vMainScale", new Vector2( Scalar( "MainUTilling", 1 ), Scalar( "MainVTilling", 1 ) ) );
		material.Set( "g_vNoiseScale", new Vector2( Scalar( "NoiseUTilling", 1 ), Scalar( "NoiseVTilling", 1 ) ) );
		material.Set( "g_vMainSpeed", new Vector2( Scalar( "MainUSpeed" ), Scalar( "MainVSpeed", Scalar( "mainVScroll", 0.7f ) ) ) );
		material.Set( "g_vNoiseSpeed", new Vector2( Scalar( "NoiseUSpeed" ), Scalar( "NoiseVSpeed", 0.5f ) ) );
		material.Set( "g_vDistortionAmount", Vector2.One * Scalar( "DistortionScale" ) );
		material.Set( "g_vRange", new Vector2( Scalar( "rgbMin" ), Scalar( "rgbMax", 1 ) ) );
		material.Set( "g_flMidPoint", Math.Clamp( Scalar( "midPoint", 0.5f ), 0.001f, 0.999f ) );
		material.Set( "g_flRootColor", Scalar( "rootColor" ) );
		material.Set( "g_flRootAlpha", Scalar( "rootAlpha" ) );
		float alpha = Scalar( "alpha" );
		material.Set( "g_vAlpha", new Vector2( alpha, alpha + MathF.Max( 0.001f, Scalar( "alphaEdge", 0.05f ) ) ) );
	}
}
