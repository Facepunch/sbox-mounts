// Apex Legends (R5) Per-Pixel RMAP Landscape Terrain Shader (r5_terrain.shader).
// Renders Season 24+ RMAP heightfield terrain in a single material pass with seamless per-pixel
// smoothstep-bilinear blending across all map PBR biomes (packed in padded 512x512 atlas tiles)
// with zero patch/quad seams and zero cross-tile mipmap bleed.
import sbox.surface.v1;

#include "sbox/engine.slangh"

[VertexLayout( VertexLayout.Common )]
public struct R5Terrain : ISurface
{
	// Padded 512x512-per-biome Texture2D atlas (480x480 core + 16px periodic gutter):
	// RGB = sRGB biome albedo, A = dielectric/specular reflectance luma
	[Srgb] Texture2D BiomeColor;
	// RG = BC5-decoded tangent normal XY (0..1 -> -1..1), B = gloss (1 - roughness), A = AO * cavity
	[Srgb( false )] Texture2D BiomeNormPbr;
	// 4096x4096 RGBA8 native RMAP splat map: R = b0, G = b1, B = b2, A = (w1_4bit << 4) | w2_4bit
	[Srgb( false )] Texture2D RmapSplat;

	[Sampler( Filter.Anisotropic, Address.Clamp )] SamplerState TerrainSampler;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState MaskSampler;

	// xy: RMAP world origin, zw: RMAP world size
	float4 RmapBounds = float4( -45500.0, -45500.0, 91000.0, 91000.0 );
	// xy: RmapSplat dimensions (4096, 4096), z: world tile size in units (256), w: max biome index (count - 1)
	float4 TerrainParams = float4( 4096.0, 4096.0, 256.0, 16.0 );
	// xy: atlas grid dimensions (e.g. 4x4 or 8x4), z: slot core ratio (480/512), w: slot gutter ratio (16/512)
	float4 AtlasParams = float4( 8.0, 4.0, 0.9375, 0.03125 );
	bool FogEnabled = true;

	// Scene-global Apex map cloud-mask sun shadow projection (bound via Scene.RenderAttributes)
	[Attribute( "R5CloudMask" ), Srgb] Texture2D g_tR5CloudMask;
	[Attribute( "R5CloudMaskRowU" )] float4 g_vR5CloudMaskRowU = float4( 0, 0, 0, 0 );
	[Attribute( "R5CloudMaskRowV" )] float4 g_vR5CloudMaskRowV = float4( 0, 0, 0, 0 );
	[Attribute( "R5CloudMaskParams" )] float4 g_vR5CloudMaskParams = float4( 0, 0, 0, 0 );

	float3 SampleCloudMask( float3 worldPos )
	{
		if ( g_vR5CloudMaskParams.x < 0.5 )
			return float3( 1.0, 1.0, 1.0 );
		float2 uv = float2(
			dot( worldPos, g_vR5CloudMaskRowU.xyz ) + g_vR5CloudMaskRowU.w,
			dot( worldPos, g_vR5CloudMaskRowV.xyz ) + g_vR5CloudMaskRowV.w );
		if ( uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0 )
			return float3( 1.0, 1.0, 1.0 );
		float3 cm = g_tR5CloudMask.Sample( MaskSampler, uv ).rgb;
		return lerp( float3( 1.0, 1.0, 1.0 ), cm, saturate( g_vR5CloudMaskParams.y ) );
	}

	void AccumBiome( inout int ids[4], inout float wts[4], int bid, float w )
	{
		if ( w <= 0.0001 )
			return;
		[unroll]
		for ( int i = 0; i < 4; i++ )
		{
			if ( ids[i] == bid )
			{
				wts[i] += w;
				return;
			}
			if ( ids[i] < 0 )
			{
				ids[i] = bid;
				wts[i] = w;
				return;
			}
		}
		int minIdx = 0;
		[unroll]
		for ( int i = 1; i < 4; i++ )
		{
			if ( wts[i] < wts[minIdx] )
				minIdx = i;
		}
		if ( w > wts[minIdx] )
		{
			ids[minIdx] = bid;
			wts[minIdx] = w;
		}
	}

	void AccumSplatTexel( int2 cp, float cellW, int maxBid, inout int ids[4], inout float wts[4] )
	{
		if ( cellW <= 0.0001 )
			return;
		float4 s = RmapSplat.Load( int3( cp, 0 ) );
		int b0 = clamp( (int)round( s.r * 255.0 ), 0, maxBid );
		int b1 = clamp( (int)round( s.g * 255.0 ), 0, maxBid );
		int b2 = clamp( (int)round( s.b * 255.0 ), 0, maxBid );
		int packed = (int)round( s.a * 255.0 );
		float w1 = float( packed >> 4 ) * ( 1.0 / 15.0 );
		float w2 = float( packed & 15 ) * ( 1.0 / 15.0 );
		float w0 = max( 0.0, 1.0 - w1 - w2 );
		AccumBiome( ids, wts, b0, cellW * w0 );
		if ( w1 > 0.001 )
			AccumBiome( ids, wts, b1, cellW * w1 );
		if ( w2 > 0.001 )
			AccumBiome( ids, wts, b2, cellW * w2 );
	}

	void SampleAtlasPlane( int bid, float2 uv, float2 ddxUv, float2 ddyUv, out float4 col, out float4 normPbr )
	{
		int cols = max( (int)round( AtlasParams.x ), 1 );
		float2 invGrid = 1.0 / max( AtlasParams.xy, float2( 1.0, 1.0 ) );
		int sx = bid % cols;
		int sy = bid / cols;

		float coreRatio = AtlasParams.z;   // 480 / 512 = 0.9375
		float gutter = AtlasParams.w;      // 16 / 512 = 0.03125
		float2 localUv = gutter + frac( uv ) * coreRatio;
		float2 atlasUv = ( float2( sx, sy ) + localUv ) * invGrid;

		// Clamp texel footprint to <= 16 texels so mip stays <= 4 where the 16px wrapped gutter is >= 1 texel wide.
		float maxFoot = max( length( ddxUv ), length( ddyUv ) ) * 480.0;
		float clampScale = maxFoot > 16.0 ? ( 16.0 / maxFoot ) : 1.0;
		float2 dScale = ( coreRatio * clampScale ) * invGrid;
		float2 ddxA = ddxUv * dScale;
		float2 ddyA = ddyUv * dScale;

		col = BiomeColor.SampleGrad( TerrainSampler, atlasUv, ddxA, ddyA );
		normPbr = BiomeNormPbr.SampleGrad( TerrainSampler, atlasUv, ddxA, ddyA );
	}

	void SampleBiomeTriplanar( int bid, float3 triW,
		float2 uvZ, float2 ddxZ, float2 ddyZ,
		float2 uvX, float2 ddxX, float2 ddyX,
		float2 uvY, float2 ddxY, float2 ddyY,
		out float4 col, out float4 normPbr )
	{
		if ( triW.z > 0.94 )
		{
			SampleAtlasPlane( bid, uvZ, ddxZ, ddyZ, col, normPbr );
			return;
		}
		col = 0;
		normPbr = 0;
		float4 c, np;
		if ( triW.z > 0.01 )
		{
			SampleAtlasPlane( bid, uvZ, ddxZ, ddyZ, c, np );
			col += c * triW.z;
			normPbr += np * triW.z;
		}
		if ( triW.x > 0.01 )
		{
			SampleAtlasPlane( bid, uvX, ddxX, ddyX, c, np );
			col += c * triW.x;
			normPbr += np * triW.x;
		}
		if ( triW.y > 0.01 )
		{
			SampleAtlasPlane( bid, uvY, ddxY, ddyY, c, np );
			col += c * triW.y;
			normPbr += np * triW.y;
		}
	}

	void EvalTerrain( SurfaceInput i, out float3 outAlbedo, out float3 outNormal, out float outRoughness, out float outAo, out float3 outSpec )
	{
		float2 splatDim = max( TerrainParams.xy, float2( 1.0, 1.0 ) );
		int2 maxCoord = int2( splatDim ) - int2( 1, 1 );
		int maxBid = max( (int)round( TerrainParams.w ), 0 );

		float2 uvSplat = ( i.Position.xy - RmapBounds.xy ) / max( RmapBounds.zw, float2( 1.0, 1.0 ) );
		float2 tc = uvSplat * splatDim - 0.5;
		int2 p0 = int2( floor( tc ) );
		float2 fr = saturate( frac( tc ) );

		int ids[4] = { -1, -1, -1, -1 };
		float wts[4] = { 0.0, 0.0, 0.0, 0.0 };

		int2 c00 = clamp( p0, int2( 0, 0 ), maxCoord );
		int2 c10 = clamp( p0 + int2( 1, 0 ), int2( 0, 0 ), maxCoord );
		int2 c01 = clamp( p0 + int2( 0, 1 ), int2( 0, 0 ), maxCoord );
		int2 c11 = clamp( p0 + int2( 1, 1 ), int2( 0, 0 ), maxCoord );

		AccumSplatTexel( c00, ( 1.0 - fr.x ) * ( 1.0 - fr.y ), maxBid, ids, wts );
		AccumSplatTexel( c10, fr.x * ( 1.0 - fr.y ), maxBid, ids, wts );
		AccumSplatTexel( c01, ( 1.0 - fr.x ) * fr.y, maxBid, ids, wts );
		AccumSplatTexel( c11, fr.x * fr.y, maxBid, ids, wts );

		float totalW = wts[0] + wts[1] + wts[2] + wts[3];
		if ( totalW <= 0.0001 )
		{
			ids[0] = 0;
			wts[0] = 1.0;
			totalW = 1.0;
		}
		float invTotalW = 1.0 / totalW;

		// Precompute triplanar UVs & screen-space derivatives once outside dynamic biome branches.
		float invTile = 1.0 / max( TerrainParams.z, 1.0 );
		float3 wp = i.Position;
		float2 uvZ = float2( wp.x, -wp.y ) * invTile;
		float2 uvX = float2( wp.y, -wp.z ) * invTile;
		float2 uvY = float2( wp.x, -wp.z ) * invTile;
		float2 ddxZ = ddx( uvZ ); float2 ddyZ = ddy( uvZ );
		float2 ddxX = ddx( uvX ); float2 ddyX = ddy( uvX );
		float2 ddxY = ddx( uvY ); float2 ddyY = ddy( uvY );

		float3 nWs = i.Normal * rsqrt( max( dot( i.Normal, i.Normal ), 1e-6 ) );
		// Heightfield terrain is z = f(x, y): keep 0..63 deg slopes 100% pure top-down planar (wp.x, -wp.y) so
		// circular moon craters and gentle hills never get radial side-projection stretching, and only fade in
		// side triplanar planes on near-vertical cliffs (> 63 deg, abs(nWs.z) < 0.45).
		float sideFade = smoothstep( 0.45, 0.20, abs( nWs.z ) );
		float2 sideN = pow( max( abs( nWs.xy ), 1e-4 ), 4.0 );
		sideN /= max( sideN.x + sideN.y, 1e-5 );
		float3 triW = float3( sideN.x * sideFade, sideN.y * sideFade, 1.0 - sideFade );

		float3 albedoSum = 0;
		float2 nxySum = 0;
		float glossSum = 0;
		float aoSum = 0;
		float specSum = 0;
		float effWTotal = 0;

		[unroll]
		for ( int k = 0; k < 4; k++ )
		{
			float w = wts[k] * invTotalW;
			if ( ids[k] < 0 || w <= 0.002 )
				continue;
			float4 col;
			float4 np;
			SampleBiomeTriplanar( ids[k], triW, uvZ, ddxZ, ddyZ, uvX, ddxX, ddyX, uvY, ddxY, ddyY, col, np );
			// Height-modulated organic blend using biome cavity/AO and surface relief so transitions break up
			// naturally at full PBR texel resolution instead of looking like a soft low-res airbrush.
			float microH = np.a * 0.65 + dot( col.rgb, float3( 0.25, 0.50, 0.25 ) ) * 0.35;
			float ew = pow( max( w, 1e-4 ), 1.35 ) * ( 0.55 + 0.90 * microH );
			albedoSum += col.rgb * ew;
			specSum += col.a * ew;
			nxySum += ( np.rg * 2.0 - 1.0 ) * ew;
			glossSum += np.b * ew;
			aoSum += np.a * ew;
			effWTotal += ew;
		}

		float invEff = 1.0 / max( effWTotal, 1e-5 );
		outAlbedo = albedoSum * invEff;
		float2 xy = clamp( nxySum * invEff, -0.95, 0.95 );
		float gloss = saturate( glossSum * invEff );
		outRoughness = clamp( 1.0 - gloss, 0.04, 0.98 );
		outAo = saturate( aoSum * invEff );
		float specLuma = clamp( specSum * invEff, 0.02, 0.16 );
		outSpec = float3( specLuma, specLuma, specLuma );

		float3 tangentNormal = float3( xy.x, -xy.y, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
		float tuLen2 = dot( i.TangentU, i.TangentU );
		float tvLen2 = dot( i.TangentV, i.TangentV );
		float3 tU = tuLen2 > 1e-6 ? i.TangentU * rsqrt( tuLen2 ) : float3( 1, 0, 0 );
		float3 tV = tvLen2 > 1e-6 ? i.TangentV * rsqrt( tvLen2 ) : float3( 0, -1, 0 );
		float3 combinedN = tangentNormal.x * tU + tangentNormal.y * tV + tangentNormal.z * nWs;
		float cnLen2 = dot( combinedN, combinedN );
		outNormal = cnLen2 > 1e-6 ? combinedN * rsqrt( cnLen2 ) : nWs;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float3 albedo, normal, spec;
		float roughness, ao;
		EvalTerrain( i, albedo, normal, roughness, ao, spec );
		o.Albedo = albedo;
		o.Normal = normal;
		o.Roughness = roughness;
		o.Metalness = 0;
		o.AmbientOcclusion = ao;
		o.Opacity = 1;
		o.Fog = FogEnabled;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		float3 albedo, normal, spec;
		float roughness, ao;
		EvalTerrain( i, albedo, normal, roughness, ao, spec );
		o.Albedo = albedo;
		o.Normal = normal;
		o.Roughness = roughness;
		o.Metalness = 0;
		o.AmbientOcclusion = ao;
		o.Opacity = 1;
		o.Emission = 0;
		o.Fog = FogEnabled;

		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterialWithSpecular( o, spec );
		if ( g_vR5CloudMaskParams.x > 0.5 )
		{
			float3 cloudShadow = SampleCloudMask( i.Position );
			light.Diffuse *= cloudShadow;
			light.Specular *= cloudShadow;
		}

		float3 color = light.Color( o );
		if ( FogEnabled && lighting.FogEnabled() )
			color = Fog::Apply( i.Position, i.ScreenPosition.xy, color );
		color = any( isnan( color ) || isinf( color ) ) ? 0 : clamp( color, 0.0, 64.0 );
		return float4( color, 1.0 );
#else
		return 0;
#endif
	}
}
