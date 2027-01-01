namespace UnrealEngine5.Palworld;

internal sealed partial class MaterialInstance
{
	void Environment()
	{
		var ratio = Scalar( "POM HeightRatio" );
		if ( ratio != 0 && Map( "POM HeightMap" ) is { } height )
		{
			material.Set( "g_tHeight", height );
			material.Set( "g_flHeightRatio", ratio );
		}

		var detail = Map( "DetailColor Texture", "Detail Diffuse", "Detail Albedo", "Detail Color", "LSC_DetailTexture" );
		var normal = Map( "Detail Normal Map", "Detail Normal", "DetailNormal", "LSC_DetailNormalTexture" );
		if ( detail is not null ) material.Set( "g_tDetailColor", detail );
		if ( normal is not null ) material.Set( "g_tDetailNormal", normal );
		var detailMask = Map( "Detail Mask" );
		material.Set( "g_bHasDetailMask", detailMask is not null );
		var scale = UV( "DetailNormal UV Scale" );
		if ( detailMask is not null )
		{
			scale = new( Scalar( "DetailTextureUv_Tiling.X", 1 ), Scalar( "DetailTextureUv_Tiling.Y", 1 ) );
			material.Set( "g_tDetailMask", detailMask );
			material.Set( "g_vDetailTint", RGB( "DetailColor", 1 ) );
			material.Set( "g_vDetailRoughness", new Vector2( Scalar( "Detail Roughness Mul", 1 ), Scalar( "Detail Roughness Add" ) ) );
		}
		material.Set( "g_vDetailScale", scale );
		material.Set( "g_vDetailBlend", new Vector2( detail is null ? 0 : Scalar( "Detail Intensity", Scalar( "Diffuse Blend", 0.5f ) ), normal is null ? 0 : Scalar( "Normal Blend", 1 ) ) );
		var dirt = Map( "Dirt Texture" );
		if ( dirt is not null ) material.Set( "g_tDirt", dirt );
		material.Set( "g_flDirtStrength", dirt is null ? 0f : Scalar( "Dirt Intensity", 1 ) );

		var top = Map( "Top Base Texture", "Top Layer Albedo" );
		float rate = Scalar( "Top Rate", 1 );
		material.Set( "g_bHasTop", top is not null && rate > 0 );
		if ( top is null || rate <= 0 ) return;
		var topNormal = Map( "Top Normal Map" );
		var topMasks = Map( "Top MetallicRoughnessOcclusionSpecularTexture" );
		var sub = Map( "Top Subsurface Texture" );
		material.Set( "g_tTopColor", top );
		material.Set( "g_vTopScale", UV( "Top UV Scale" ) );
		material.Set( "g_vTopTint", RGB( "Top BaseColor", 1 ) * RGB( "Hue Top", 1 ) );
		material.Set( "g_flTopRate", rate );
		material.Set( "g_flTopNoise", Scalar( "Top Noise Strength" ) );
		material.Set( "g_flTopRoughness", Scalar( "Top Roughness", Scalar( "Roughness", 0.5f ) ) );
		material.Set( "g_flTopSpecular", Scalar( "Top Specular", 0.5f ) * 2 );
		material.Set( "g_tTopNormal", topNormal ?? Texture.White );
		material.Set( "g_flTopNormalStrength", topNormal is null ? 0 : Scalar( "Top Normal Map Intensity", 1 ) );
		material.Set( "g_bHasTopMasks", topMasks is not null );
		material.Set( "g_bHasTopSubsurface", sub is not null );
		if ( topMasks is not null ) material.Set( "g_tTopMasks", topMasks );
		if ( sub is not null )
		{
			material.Set( "g_tTopSubsurface", sub );
			material.Set( "g_vTopTransmission", RGB( "Top Subsurface Color", 1 ) );
		}
	}

	void Foliage()
	{
		material.Set( "g_flUpNormalRate", Scalar( "Up Normal Rate" ) );
		material.Set( "g_flObjectHeight", MathF.Max( Scalar( "Object Height", 1 ) / 2.54f, 0.01f ) );
		material.Set( "g_flBendSpeed", Scalar( "Trunk Bend Speed" ) );
		material.Set( "g_flShakeSpeed", Scalar( "Shake Speed" ) );
		material.Set( "g_vBend", Offset( "Trunk Bend Offset" ) * Scalar( "Trunk Bend Intensity" ) );
		material.Set( "g_vShake", Offset( "Shake Offset" ) );
	}

	Vector3 Offset( string name )
	{
		var v = Vector( name );
		return new Vector3( v.x, -v.y, v.z ) / 2.54f;
	}

	void Glass()
	{
		material.Attributes.Set( "bWantsFBCopyTexture", 1 );
		bool water = data.Master is "M_PalSpaWater" or "M_Pal_Water" or "M_Pal_River";
		material.Set( "g_bWater", water );
		material.Set( "g_flIOR", MathF.Max( 1, Scalar( "IOR", Scalar( "Refract", Scalar( "Jewel Refraction", Scalar( "Refraction", water ? 1.333f : 1.5f ) ) ) ) ) );
		material.Set( "g_flFresnelPower", Scalar( "Refraction Fresnel Power", Scalar( "Fresnel Exponent", 5 ) ) );
		material.Set( "g_flRefractionTint", Scalar( "Jewel Refract Color Rate" ) );
		material.Set( "g_vRimColor", RGB( "Fresnel Emissive Color" ) );
		if ( !water ) return;
		if ( data.Master == "M_Pal_River" )
		{
			// Convert the extinction coefficients from inverse centimetres to inverse inches.
			material.Set( "g_vAbsorption", RGB( "AbsorptionColor" ) * Scalar( "AbsorptionCoefficients" ) * 2.54f );
			material.Set( "g_vScattering", RGB( "ScatteringColor" ) * Scalar( "ScatteringCoefficients" ) * 2.54f );
			material.Set( "g_flBackgroundScale", Scalar( "ColorScaleBehindWater", 1 ) );
		}
		material.Set( "g_vUVScale", UV( "Tilling" ) );
		material.Set( "g_vWaveSpeed", new Vector2( Scalar( "MainWaveSpeedY", Scalar( "FlowSpeed_Linear" ) ), Scalar( "SubWaveSpeedY" ) ) );
		material.Set( "g_vFoam", new Vector4( RGB( "FoamColor", 1 ), Scalar( "FoamAlpha" ) ) );
		material.Set( "g_flFoamDistance", Scalar( "FoamDistance" ) / 2.54f );
	}
}
