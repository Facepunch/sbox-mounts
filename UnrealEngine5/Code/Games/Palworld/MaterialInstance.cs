namespace UnrealEngine5.Palworld;

/// <summary>Bind the resolved Unreal instance to the surface for its master material.</summary>
internal sealed partial class MaterialInstance( Mount mount, MaterialData data )
{
	Material material;
	float Scalar( string name, float fallback = 0 ) => data.Scalars.GetValueOrDefault( name, fallback );
	Vector4 Vector( string name, Vector4 fallback = default ) => data.Vectors.GetValueOrDefault( name, fallback );
	Vector2 UV( string name, float fallback = 1 )
	{
		var v = Vector( name, Scalar( name, fallback ) );
		return new( v.x, v.y );
	}

	Vector3 RGB( string name, Vector4 fallback = default )
	{
		var v = Vector( name, fallback );
		return new( v.x, v.y, v.z );
	}

	Texture Resolve( string asset ) => Resolve( asset, out _ );

	Texture Resolve( string asset, out bool srgb )
	{
		srgb = false;
		if ( mount.TexturePath( asset ) is not { } path || Texture.Load( path, warnOnMissing: false ) is not { IsError: false } texture ) return null;
		srgb = mount.IsSrgb( asset );
		return texture;
	}

	Texture Map( params ReadOnlySpan<string> names ) => Map( out _, names );

	Texture Map( out bool srgb, params ReadOnlySpan<string> names )
	{
		foreach ( var name in names )
			if ( data.Textures.TryGetValue( name, out var asset ) && Resolve( asset, out srgb ) is { } texture ) return texture;
		srgb = false;
		return null;
	}

	// The same parameter can reference either linear or sRGB textures across instances.
	void ColorMap( Texture color, bool srgb )
	{
		material.Set( "g_bUseLinearColor", !srgb && color is not null );
		material.Set( "g_tColor", color ?? Texture.White );
		if ( !srgb && color is not null ) material.Set( "g_tLinearColor", color );
	}

	Texture DefaultMap( string name ) => DefaultMap( name, out _ );

	Texture DefaultMap( string name, out bool srgb )
	{
		srgb = false;
		foreach ( var asset in data.Defaults )
			if ( asset.EndsWith( name, StringComparison.OrdinalIgnoreCase ) && Resolve( asset, out srgb ) is { } texture ) return texture;
		return null;
	}

	public Material Create( string path )
	{
		if ( data.Master is "WorldGridMaterial" or "DefaultMaterial"
			&& DefaultMap( "_Grid_M" ) is { } grid && DefaultMap( "_Grid_N" ) is { } normal )
		{
			material = Material.Create( path, "shaders/palworld/grid.shader" );
			material.Set( "g_tGrid", grid );
			material.Set( "g_tNormal", normal );
			return material;
		}

		bool translucent = data.Blend is 2 or 4 or 5;
		var shader = data.Master switch
		{
			"M_Pal_Fire" or "M_Pal_Dream" or "M_Pal_Twinkle" or "M_Pal_Manticore_Fire" or "M_VFX_Env_WaterFall"
				or "M_Aurora" or "M_AuroraBottom" => "effects",
			"M_Impostor_FullSphere" or "M_Impostor_SimpleOffset" => "impostor",
			"M_PalLit_Foliage" or "M_PalLit_EmiTime_Foliage" or "M_MasterMaterialLeaves" or "master_leaves" or "master_foliage" => "foliage",
			"M_PalSpaWater" or "M_Pal_Water" or "M_Pal_River" or "M_PalLit_Ice" or "M_PropGlass_Wall_Glass" or "M_PalProp_Glass" or "M_Asset_Glass" => "glass",
			"M_PalLit_Jewel" when translucent => "glass",
			_ when translucent && data.Master?.Contains( "Glass", StringComparison.OrdinalIgnoreCase ) == true => "glass",
			"M_PalLit_Crystal" or "M_PBR_Crystal_Base_Opaque" or "M_MoonQueen_Extra" or "M_IceCool" or "M_IceCool_Top" => "crystal",
			_ when data.Scalars.ContainsKey( "FramesXY" ) && data.Vectors.ContainsKey( "Pivot Offset" ) => "impostor",
			_ when translucent || data.Blend == 3 => "surface",
			"M_PalLit_Env" or "M_PalLit_Top" or "M_PalLit_tilingScale" => "environment",
			_ when data.Textures.ContainsKey( "Top Base Texture" ) || data.Textures.ContainsKey( "Detail Albedo" ) || data.Textures.ContainsKey( "DetailColor Texture" ) => "environment",
			_ => "surface"
		};

		material = Material.Create( path, $"shaders/palworld/{shader}.shader" );
		material.SetFeature( "F_RENDER_BACKFACES", data.TwoSided ? 1 : 0 );
		if ( shader == "effects" )
		{
			Effect();
			return material;
		}

		material.SetFeature( "F_ALPHA_TEST", data.Blend == 1 ? 1 : 0 );
		material.Set( "g_flAlphaTestReference", data.Cutoff );
		if ( shader == "impostor" )
		{
			Impostor();
			return material;
		}

		Surface();
		if ( (shader is "surface" or "glass") && data.Scalars.ContainsKey( "Jewel Roughness" ) )
		{
			material.Set( "g_bHasJewel", true );
			material.Set( "g_tJewelMask", Map( "Jewel Mask" ) ?? Texture.White );
			material.Set( "g_vJewel", new Vector2( Scalar( "Jewel Metallic" ), Scalar( "Jewel Roughness" ) ) );
		}

		switch ( shader )
		{
			case "environment": Environment(); break;
			case "foliage": Foliage(); break;
			case "glass": Glass(); break;
			case "crystal": Crystal(); break;
			default:
				material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
				material.SetFeature( "F_ADDITIVE", data.Blend == 3 ? 1 : 0 );
				Standard();
				break;
		}
		return material;
	}

	enum Packing { None, Mros, Orm, Rma, MetallicRoughness, Mro }

	// Masters with no instance override can have several texture imports with no parameter names.
	string DefaultColor() => data.Master switch
	{
		"M_Wood_8" => "_Wood_7",
		"M_Mesh_Elec" => "_RibbonOpacity",
		"Mat_MissileFlame" => "_ExhaustFlame",
		"M_Sky_Panning_Clouds2" => "_Sky_Blue",
		"M_Material_" => "_Saddle",
		"M_Wave_Tile" => "_Tile_00",
		"M_demon" => "_Deamon",
		"M_Fire_Tornado_Body" => "_Tornado_06",
		"M_pal_b08_cliff_Rock_MASTER_02" => "_Snow_01",
		"M_OctaviaShotgun001_Moniter" => "_Moniter_DM",
		"M_Male_Body" => "_UE4Logo_Mask",
		"MTL_LSC_Heat_Master" => "_Smoke_msk",
		_ => null
	};

	void Surface()
	{
		var color = Map( out var srgb, "Base Texture", "Base Color Linear Grayscale", "BaseColor", "Base Color", "Base_Color", "Albedo", "Albedo ", "MainTex", "MainTexture",
			"Texture", "Texture01", "BaseColorMap", "Diffuse", "BC", "LSC_BaseColorTexture", "1st_Albedo", "Eye White Texture",
			"Color", "Difuse texture", "Base Albedo", "ColorTexture", "L1AlbedoT", "Base", "Root Diffuse", "GlassTexture", "Flower BaseColor",
			"Glass_AlbedoMask", "Bace Color", "AlbedoT", "Albedo (Alpha)", "Basecolor-AlphaClip", "D", "Diffuse_Opacity",
			"Cliff01_Dif", "SkyTexture", "Flipbook_Sheet", "Texture (2)", "Albedo_Map", "AlbedoTexture", "Bark texture",
			"Leafes Difuse", "detail_Albedo_Map", "LSC_TextureLavaColdBaseColor" );
		var normal = Map( "Normal Map", "Normal", "NormalMap", "MainNormalMap", "LSC_NormalTexture", "N", "Normals",
			"Base Normal", "NormalTexture", "Normal_Map", "Main_Normal_Input", "GlassNormal", "WaveNormalMap", "Glass_Normal", "NormalT", "Texture (4)", "Baked_Normal",
			"Bark Normal", "Leafes Normal Map", "LSC_TextureLavaColdNormal", "LinearNormal", "L1NormalT" );
		var emission = Map( "Emissive Texture", "Emissive", "EmissiveMap", "Emission", "LSC_TextureLavaEmissive", "ObjectEmitter Texture" );
		var sub = Map( "Subsurface Texture", "Subsurface" );
		if ( data.Textures.GetValueOrDefault( "Emissive Texture" ) == "/Interchange/gltf/Textures/T_White_Linear" )
			emission = Texture.White;
		var packing = Packing.Mros;
		var masks = Map( out var srgbMasks, "MetallicRoughnessOcclusionSpecularTexture", "MaskMap" );
		if ( masks is null )
		{
			packing = Packing.Orm;
			masks = Map( out srgbMasks, "ORM", "AO_R_MT", "1st_ORM", "ARM", "Oclusion Roughness Metallic", "AO_R_Met", "AORM", "Base ORM", "ORM map (AO Rough Metalic)",
				"ARMH", "Occlusion_Roughness_Metallic_Height", "Texture (1)", "Masks", "Material Masks" );
		}
		if ( masks is null )
		{
			packing = Packing.Rma;
			masks = Map( out srgbMasks, "RMA", "Base RMA" );
		}
		if ( masks is null )
		{
			packing = Packing.MetallicRoughness;
			masks = Map( out srgbMasks, "Metallic(R)/Roughness(G)", "Metallic(R) Roughness(G) Emissive(B) Thickness (A)" );
		}
		if ( masks is null )
		{
			packing = Packing.Mro;
			masks = Map( out srgbMasks, "MRAO", "MT(R)_R(G)_AO(B)", "MT_R_AO", "Glass_MRAO", "L1MasksT" );
		}

		if ( data.Master == "M_Rocks" && data.Textures.ContainsKey( "Param" ) )
		{
			color = Map( out srgb, "Param" );
			masks = Map( out srgbMasks, "Param_1" );
			normal = Map( "Param_2" );
			packing = Packing.Orm;
		}

		// A cooked master has texture imports but no editable graph. Only infer roles from explicit suffixes.
		bool landscape = data.Master is "M_Rock_MASTER_01" or "M_BackgroundMountains" or "M_Mountains_01" or "pal_b00_cliff_M_Rock_MASTER_01";
		if ( data.Parent is null || data.Textures.Count == 0 || (color is null && landscape) )
		{
			foreach ( var asset in data.Defaults )
			{
				if ( !asset.StartsWith( "/Game/", StringComparison.Ordinal ) ) continue;
				switch ( asset[(asset.LastIndexOf( '_' ) + 1)..].ToLowerInvariant() )
				{
					case "n" or "normal" or "nrm" or "normal2048": normal ??= Resolve( asset ); break;
					case "orm" or "aorm" or "occlusionroughnessmetallic" or "occlusionroughnessmetallic2048":
						if ( masks is null ) { masks = Resolve( asset, out srgbMasks ); packing = Packing.Orm; }
						break;
					case "e" or "emissive" or "emission": emission ??= Resolve( asset ); break;
					case "b" or "bc" or "basecolor" or "color" or "albedo" or "d" or "tex" or "tree"
						or "c" or "a" or "bsm" or "basecolor2048" or "albedotransparency": color ??= Resolve( asset, out srgb ); break;
					default:
						if ( data.Defaults.Length == 1 ) color ??= Resolve( asset, out srgb );
						break;
				}
			}
		}

		if ( data.Master == "SplineThicken_Master" )
			normal ??= DefaultMap( "_Normal_Tex" );
		if ( color is null && DefaultColor() is { } suffix ) color = DefaultMap( suffix, out srgb );
		if ( data.Master == "M_Material_" ) normal ??= DefaultMap( "_SaddleNORMALMAP" );
		if ( data.Master == "M_PalSpaWater" ) normal ??= DefaultMap( "_normal" );
		if ( data.Master is "MTL_LSC_LavaFlow_MASTER" or "MTL_LSC_LavaLake_MASTER" )
		{
			color ??= DefaultMap( "_col", out srgb );
			normal ??= DefaultMap( "_nrm" );
			emission ??= DefaultMap( "_ilum" );
		}
		var tint = RGB( "BaseColor", Vector( "Base Color", Vector( "Color", Vector( "Diffuse (1)", 1 ) ) ) ) * RGB( "Hue", 1 );
		if ( data.Textures.GetValueOrDefault( "Base Texture" ) == "/Engine/EngineResources/Gray" ) tint *= 0.5f;
		tint *= RGB( "LSC_LavaColdBaseColorMultiplier", 1 ) * RGB( "L1Color", 1 );
		tint *= Scalar( "Value", 1 ) * Scalar( "Base Color Intensity", 1 );
		float opacity = Scalar( "Opacity", 1 );
		if ( data.Blend == 2 ) opacity = Scalar( "Transparency", opacity );
		if ( data.Master is "M_PalSpaWater" or "M_Pal_Water" or "M_Pal_River" )
		{
			var water = Vector( "Color", Vector( "Deep Scattering", Vector( "ScatteringColor" ) ) );
			opacity = Scalar( "River Opacity", water.w );
			tint = new( water.x, water.y, water.z );
		}
		if ( data.Master == "M_Asset_Glass" )
		{
			tint *= RGB( "Inner_Color", 1 );
			opacity = Scalar( "Inner_Opacity", opacity );
		}
		if ( data.Master == "M_PalLit_Jewel" ) opacity = Scalar( "Jewel Opacity", opacity );
		material.Set( "g_vTint", new Vector4( tint, opacity ) );
		material.Set( "g_vUVScale", UV( "UV Scale" ) * Scalar( "TilingScale", 1 ) );
		material.Set( "g_vUVOffset", UV( "UVOffset0", 0 ) );
		material.Set( "g_flSaturation", 1 + Scalar( "Saturation" ) - Scalar( "Desaturation" ) );
		material.Set( "g_flContrast", Scalar( "Contrast", 1 ) );
		ColorMap( color, srgb );
		material.Set( "g_tNormal", normal ?? Texture.White );
		material.Set( "g_bUseSrgbMasks", srgbMasks );
		if ( masks is not null ) material.Set( srgbMasks ? "g_tSrgbMasks" : "g_tMasks", masks );
		material.Set( "g_nMaskLayout", masks is null ? 0 : (int)packing );
		material.Set( "g_tEmission", emission ?? Texture.Black );
		material.Set( "g_flEmissionStrength", emission is null ? 0f : Scalar( "Emissive Texture Intensity", Scalar( "Emissive Intensity", 1 ) ) );
		material.Set( "g_flNormalStrength", normal is null ? 0f : Scalar( "Normal Map Intensity", 1 ) );
		material.Set( "g_flRoughness", Scalar( "Roughness", 0.5f ) );
		material.Set( "g_flMetalness", Scalar( "Metallic", Scalar( "Metalness" ) ) );
		material.Set( "g_vMetalnessAdjust", new Vector2( Scalar( "Metallic Mul", 1 ), Scalar( "Metallic Add" ) ) );
		material.Set( "g_vRoughnessAdjust", new Vector2( Scalar( "Roughness Mul", 1 ), Scalar( "Roughness Add" ) ) );
		material.Set( "g_flOcclusionAdd", Scalar( "Occlusion Add" ) );
		// Unreal's dielectric Specular defaults to 0.5 (4% reflectance).
		material.Set( "g_flSpecularScale", MathF.Max( Scalar( "Specular", 0.5f ), 0 ) * 2 );
		material.Set( "g_bHasSubsurface", sub is not null );
		material.Set( "g_tSubsurface", sub ?? Texture.Black );
		material.Set( "g_vTransmissionColor", RGB( "Subsurface Color", Vector( "SubsurfaceColor", 1 ) ) * Scalar( "SSS_Amount(Opacity)", Scalar( "SSS Intensity", 1 ) ) );
	}

	void Standard()
	{
		var iris = Map( "Eye Cornea Texture" );
		var pupil = iris is null ? null : Map( "Eye Pupil Texture" );
		var mask = Map( "BaseColor Mask", "Base Color Mask" );
		material.Set( "g_bHasEyes", pupil is not null );
		if ( pupil is not null )
		{
			material.Set( "g_tIris", iris );
			material.Set( "g_tPupil", pupil );
			material.Set( "g_tHighlight", Map( "Eye Highlight Texture" ) ?? Texture.Black );
			material.Set( "g_vEyeDepth", new Vector3( Scalar( "Eye Cornea Height" ), Scalar( "Eye Pupil Height" ), Scalar( "Eye Highlight Height" ) ) * 0.01f );
		}

		material.Set( "g_tColorMask", mask ?? Texture.White );
		material.Set( "g_bHasColorMask", mask is not null && pupil is null );
		material.Set( "g_vMaskTint", RGB( "Masked BaseColor", 1 ) * Scalar( "Masked BaseColor Brightness", 1 ) );
		material.Set( "g_flMaskSaturation", Scalar( "Masked BaseColor Saturation", 1 ) );
		material.Set( "g_vHueShift", new Vector2( Scalar( "Masked BaseColor Hue" ), Scalar( "Rainbow Speed" ) ) );
		material.Set( "g_vScroll", UV( "Panner Speed", 0 ) + UV( "LSC_SpeedLavaCold", 0 ) );
		material.Set( "g_vRimColor", RGB( "Fresnel Emissive Color" ) );
		material.Set( "g_vRim", new Vector2( Scalar( "Fresnel Exponent" ), Scalar( "Fresnel Fraction" ) ) );
		material.Set( "g_flHalfLambert", Scalar( "Half Lambert" ) );
		material.Set( "g_flToonyFactor", Scalar( "Toony Factor" ) );
		material.Set( "g_vEmissionColor", RGB( "Emissive Color", Vector( "LSC_LavaColor", 1 ) ) );
		var matcap = data.Master == "M_PalPropMatcap_DarkParts_Inside" ? DefaultMap( "_matcap" ) : null;
		if ( matcap is not null )
		{
			material.Set( "g_bHasMatcap", true );
			material.Set( "g_tMatcap", matcap );
		}
		var transparency = data.Blend == 1 ? Map( "Transparency Mask" ) : null;
		if ( transparency is not null )
		{
			material.Set( "g_tTransparencyMask", transparency );
			material.Set( "g_flTransparency", Scalar( "Transparency" ) );
		}
		if ( data.Master is "MTL_LSC_LavaFlow_MASTER" or "MTL_LSC_LavaLake_MASTER" )
			material.Set( "g_vEmissionScroll", UV( "LSC_SpeedLava", 0 ) - UV( "LSC_SpeedLavaCold", 0 ) );

		var overlay = Map( "Override Base Texture" );
		material.Set( "g_bHasOverlay", overlay is not null );
		if ( overlay is not null ) material.Set( "g_tOverlay", overlay );

		var first = Map( "Override Normal Map 1" );
		var second = Map( "Override Normal Map 2" );
		if ( first is not null )
		{
			material.Set( "g_tNormalOverlay", first );
			material.Set( "g_tNormalMask", Map( "Override Normal Mask 1" ) ?? Texture.White );
		}
		if ( second is not null )
		{
			material.Set( "g_tNormalOverlay2", second );
			material.Set( "g_tNormalMask2", Map( "Override Normal Mask 2" ) ?? Texture.White );
		}
		material.Set( "g_vOverlayStrength", new Vector2( first is null ? 0 : Scalar( "Override Normal Map 1 Intensity", 1 ),
			second is null ? 0 : Scalar( "Override Normal Map 2 Intensity", 1 ) ) );
	}
}
