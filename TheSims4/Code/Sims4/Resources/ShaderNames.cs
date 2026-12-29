using System;
using System.Collections.Generic;

namespace TheSims4.Resources;

/// <summary>Sims 4 material shader hashes and behaviour classes.
/// Name table extracted from the complete 164-entry ShaderType enum; values are FNV32
/// hashes of the shader name. Behaviour sets combine the reference S4Studio/uploader
/// tables with the Sims4Mount fork by TheDimin (@TheDimin,
/// https://github.com/TheDimin/sbox-public/tree/Sims4Mount/engine/Mounting/Sandbox.Mounting.Sims4).</summary>
public static class ShaderNames
{
	public const uint DropshadowHash = 0xC09C7582u;
	public const uint ShadowmapHash = 0x21FE207Du;

	static readonly Dictionary<uint, string> Names = new()
	{
		[ 0x00A4F074u ] = "HighlightSim",
		[ 0x02C45B48u ] = "ConvertLightmap",
		[ 0x041C615Au ] = "InstancedFloorTrim",
		[ 0x071FD3D4u ] = "Occluder",
		[ 0x08CC40C4u ] = "SsaoDepth_Instanced",
		[ 0x0A0FC3A1u ] = "InstancedWindowLOD",
		[ 0x0C776AD9u ] = "HighlightSimGhost",
		[ 0x0CB82EB8u ] = "Instanced",
		[ 0x0E1BEE9Fu ] = "HighlightPhong",
		[ 0x0E722D1Du ] = "InstancedWater",
		[ 0x0F49BEA1u ] = "PickTerrain",
		[ 0x11D0B721u ] = "LotTerrain",
		[ 0x11FFA98Bu ] = "SsaoDepth_Stairs",
		[ 0x123F3EF3u ] = "SnowModel",
		[ 0x14FA335Eu ] = "FullBright",
		[ 0x155657FBu ] = "ParticleAnimFullbright",
		[ 0x1785D271u ] = "SimDropShadow",
		[ 0x1798E756u ] = "SsaoDepth_AnimatedTree",
		[ 0x17A28C4Cu ] = "BillboardClouds",
		[ 0x18120028u ] = "PickRug",
		[ 0x18C7991Bu ] = "FlipBook",
		[ 0x1E1A505Du ] = "LotSkirtThumbnail",
		[ 0x1E7230B2u ] = "HighlightDefault",
		[ 0x213D6300u ] = "PreviewWallsAndFloors",
		[ 0x21FE207Du ] = "Shadowmap",
		[ 0x22C2DCFBu ] = "PickParticleAnim",
		[ 0x26599BA4u ] = "ClubIndicator",
		[ 0x26D1704Au ] = "PickCASSim",
		[ 0x284D9726u ] = "Scrolling",
		[ 0x2916ABB3u ] = "Ssao",
		[ 0x292D042Au ] = "FountainWater",
		[ 0x2A27F5DBu ] = "WallTopBottom",
		[ 0x2A72B9A1u ] = "Rug",
		[ 0x2ABDEE25u ] = "CounterCutoutProxy",
		[ 0x2AD195F2u ] = "HeightMap",
		[ 0x2CE11842u ] = "Specular",
		[ 0x2CEBE0F5u ] = "Multicolor",
		[ 0x2F1EC66Du ] = "HighlightStairs",
		[ 0x2F2F11B9u ] = "InstancedBillboard",
		[ 0x301464C3u ] = "PickSim",
		[ 0x33B5238Fu ] = "BlockModel",
		[ 0x3869AF90u ] = "LightBillboard",
		[ 0x389A1709u ] = "InstancedGlassParallax",
		[ 0x39B04D8Eu ] = "GlassParallax",
		[ 0x3B099B6Bu ] = "PickBillboard",
		[ 0x3BACC0D7u ] = "Backdrop",
		[ 0x3C8A50DCu ] = "SsaoDepth_Default",
		[ 0x3FABBC7Cu ] = "instancedGlass",
		[ 0x413D7051u ] = "StaticTerrainLowLOD",
		[ 0x42757EBDu ] = "Gizmo",
		[ 0x43A70B79u ] = "SimGhostGlass",
		[ 0x460E93F4u ] = "ParticleAnim",
		[ 0x470D8964u ] = "SsaoDepth_Terrain",
		[ 0x48666398u ] = "PreviewAmbientLightWallsAndFloors",
		[ 0x498A636Au ] = "AnimatedTree",
		[ 0x4B1B1F07u ] = "PickCASSimGhost",
		[ 0x4CE2F497u ] = "Stairs",
		[ 0x4D7784B8u ] = "Decal",
		[ 0x500CEDC4u ] = "TerrainLightmapGeneration",
		[ 0x548394B9u ] = "SimSkin",
		[ 0x57817A81u ] = "InstancedTreeBillboard",
		[ 0x58F649EBu ] = "LargeObject",
		[ 0x5A16760Au ] = "SimGhostCAS",
		[ 0x5A4D47F9u ] = "FootprintDecal",
		[ 0x5A550D1Cu ] = "Headlights",
		[ 0x5AF16731u ] = "Additive",
		[ 0x5C770DB7u ] = "UI",
		[ 0x5EDA9CDEu ] = "Simglass",
		[ 0x63E8AD85u ] = "InstancedVertexAnim",
		[ 0x64A22356u ] = "InstancedGrass",
		[ 0x66FCB2DDu ] = "ParticleAlpha",
		[ 0x69B67078u ] = "SimGhostGlassCAS",
		[ 0x69EB86E4u ] = "TerrainLightFog",
		[ 0x6AAD2AD5u ] = "BasinWater",
		[ 0x6DA87A9Bu ] = "Particle",
		[ 0x706BADCCu ] = "Trivial",
		[ 0x723AA6E7u ] = "Simple",
		[ 0x761F9BE4u ] = "FloorFeatures",
		[ 0x78805394u ] = "VertexAnim",
		[ 0x7BD05F63u ] = "Roof",
		[ 0x7D9DB7B1u ] = "UIStencil",
		[ 0x7DB96E78u ] = "PickInstancedVertexAnim",
		[ 0x7DD0624Fu ] = "Road",
		[ 0x7DD6148Fu ] = "WallCutoutProxy",
		[ 0x7F219734u ] = "PlumbBob",
		[ 0x8109784Au ] = "LotPaint",
		[ 0x81E4395Cu ] = "HighlightAnimatedTree",
		[ 0x8345E07Fu ] = "RoadLightmapgeneration",
		[ 0x83F43D80u ] = "PickGizmo",
		[ 0x849CF021u ] = "GlassForObjectsTranslucent",
		[ 0x84C23219u ] = "FloorTrim",
		[ 0x878FF6FDu ] = "lightmapgeneration",
		[ 0x88DDC951u ] = "PickAnimatedTree",
		[ 0x89D8639Eu ] = "HighlightInstanced",
		[ 0x89F49D71u ] = "AnimatedTreeScrollingLight",
		[ 0x8A60B969u ] = "Landmark",
		[ 0x9017B045u ] = "PickDefault",
		[ 0x94B1A96Au ] = "PickBasinWater",
		[ 0x94B9A835u ] = "CASRoom",
		[ 0x95077086u ] = "WaterStencil",
		[ 0x9516A357u ] = "SimGhost",
		[ 0x9623C895u ] = "SimpleGPUParticle",
		[ 0x974FBA48u ] = "Walls",
		[ 0x97EBBC70u ] = "ShadowDecal",
		[ 0x9841DC4Bu ] = "VideoSurface",
		[ 0x9920279Au ] = "InstancedPinwheel",
		[ 0x9E3C3DFAu ] = "Water",
		[ 0x9F7B3FC6u ] = "SsaoDepth_Counters",
		[ 0x9FC16DCBu ] = "InstancedScrollingLight",
		[ 0xA1D92D7Cu ] = "BlockPreview",
		[ 0xA30A93B3u ] = "ShadowAttenuation",
		[ 0xA4172F62u ] = "Counters",
		[ 0xA596FB65u ] = "SsaoDepth_Rug",
		[ 0xA68D9E29u ] = "FlatMirror",
		[ 0xA7F78949u ] = "LotSkirtMaskThumbnail",
		[ 0xAA495821u ] = "painting",
		[ 0xAC62C597u ] = "SimpleTree",
		[ 0xADD65E10u ] = "SsaoDepth_PlumbBob",
		[ 0xAF8917B4u ] = "SsaoDepth_Walls",
		[ 0xB277A300u ] = "PickModularFloorPiece",
		[ 0xB39101ACu ] = "VertexColor",
		[ 0xB594D5F6u ] = "SsaoDepth_Sim",
		[ 0xB6097CB2u ] = "instancedFences",
		[ 0xB61FC344u ] = "PickPhong",
		[ 0xB7178269u ] = "PickInstanced",
		[ 0xB771F8DEu ] = "BabySkin",
		[ 0xB9105A6Du ] = "Phong",
		[ 0xBB85A5B7u ] = "StairRailings",
		[ 0xBC84D000u ] = "Floors",
		[ 0xC09C7582u ] = "Dropshadow",
		[ 0xC1D73353u ] = "SsaoDepth_Backdrop",
		[ 0xC589E244u ] = "TerrainVisualization",
		[ 0xCC873F28u ] = "PortalLOD",
		[ 0xCE0C0DC1u ] = "PickCounters",
		[ 0xCF46FD32u ] = "SsaoDepth_Billboard",
		[ 0xD0B4C811u ] = "LotSkirtShadowThumbnail",
		[ 0xD13E993Du ] = "SimglassCAS",
		[ 0xD20C2284u ] = "PickParticle",
		[ 0xD32EEC7Bu ] = "ThumbnailShadowPlane",
		[ 0xD507C79Eu ] = "PhongGlass",
		[ 0xD9A8E549u ] = "ParticleLight",
		[ 0xDCBFD128u ] = "ThumbnailWallAndFloor",
		[ 0xDCD56AD0u ] = "AlphaScroll",
		[ 0xDD170C69u ] = "HighlightCounter",
		[ 0xDD9B4421u ] = "ModularFloorPiece",
		[ 0xDF0863B8u ] = "SimSkinCAS",
		[ 0xE05B91AAu ] = "StaticTerrain",
		[ 0xE08BED3Fu ] = "InstancedFullBright",
		[ 0xE2918799u ] = "Shadowmapmerged",
		[ 0xE40966DCu ] = "InstancedWindow",
		[ 0xE5D98507u ] = "SculptureIce",
		[ 0xE5EBCD64u ] = "PickStairs",
		[ 0xE64EE4BDu ] = "FloorGrid",
		[ 0xE7898492u ] = "ScrollingLight",
		[ 0xF3472000u ] = "BlockHighlight",
		[ 0xF5F6EE90u ] = "AnimatedGrass",
		[ 0xF907F8F4u ] = "InstancedAdditive",
		[ 0xFA8ADB6Cu ] = "PickSimGhost",
		[ 0xFB5FF2BBu ] = "SimSilhouetteCAS",
		[ 0xFC5FC212u ] = "PhongAlpha",
		[ 0xFC6D8A0Fu ] = "Cabinet",
		[ 0xFEC4D629u ] = "FloorThickness",
		[ 0xFEF1653Eu ] = "Billboard",
	};

	static readonly Dictionary<string, uint> Values = BuildValues();
	static Dictionary<string, uint> BuildValues()
	{
		var map = new Dictionary<string, uint>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kv in Names ) map[kv.Value] = kv.Key;
		return map;
	}

	static uint Id( string name ) => Values.TryGetValue( name, out var v ) ? v : Fnv.Hash32( name );
	static HashSet<uint> Set( params string[] names )
	{
		var set = new HashSet<uint>();
		foreach ( var n in names ) set.Add( Id( n ) );
		return set;
	}

	public static string NameOf( uint hash ) => Names.TryGetValue( hash, out var n ) ? n : $"0x{hash:X8}";

	/// <summary>Glass / particle shaders rendered alpha-blended and two-sided.</summary>
	public static readonly HashSet<uint> Translucent = Set(
		"AlphaScroll", "ParticleAlpha", "Particle", "PhongAlpha", "PhongGlass",
		"GlassForObjects", "GlassForObjectsTranslucent", "GlassForFences", "GlassForPortals",
		"GlassForRabbitHoles", "GlassParallax", "instancedGlass", "InstancedGlassParallax",
		"SimGlass", "BuildingWindow" );

	/// <summary>Shaders that use alpha cutout by default (plus any material with an alpha map or MATD flags).</summary>
	public static readonly HashSet<uint> AlphaTest = Set(
		"Instanced", "Phong", "Rug", "Foliage", "Fence", "SimHair", "SimEyelashes",
		"AnimatedTree", "AnimatedGrass", "InstancedGrass", "SimpleTree", "InstancedTreeBillboard",
		"AnimatedTreeScrollingLight", "HighlightAnimatedTree", "PickAnimatedTree" );

	/// <summary>Foliage/fence shaders whose cutout geometry needs back faces rendered.</summary>
	public static readonly HashSet<uint> TwoSided = Set(
		"Foliage", "Fence", "AnimatedTree", "AnimatedGrass", "InstancedGrass",
		"SimpleTree", "InstancedTreeBillboard", "AnimatedTreeScrollingLight" );
}
