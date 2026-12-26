import sbox.surface.v1;

public struct TerrainVaryings
{
	public float4 Color : COLOR0;
}

/// <summary>Unity terrain: up to four layers blended by a splat map. Uv is the terrain's local XZ in metres.</summary>
[Stream( Stream.Color )]
public struct UnityTerrain : ISurface
{
	typealias Varyings = TerrainVaryings;

	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb] Texture2D Layer0Color;
	[Srgb] Texture2D Layer1Color;
	[Srgb] Texture2D Layer2Color;
	[Srgb] Texture2D Layer3Color;
	Texture2D Layer0Normal;
	Texture2D Layer1Normal;
	Texture2D Layer2Normal;
	Texture2D Layer3Normal;
	Texture2D SplatMap;

	bool UseSplat;
	bool Layer0NormalIsSet;
	bool Layer1NormalIsSet;
	bool Layer2NormalIsSet;
	bool Layer3NormalIsSet;

	float4 TerrainSize = float4( 100, 100, 0, 0 );
	float4 Tile0 = float4( 1, 1, 0, 0 );
	float4 Tile1 = float4( 1, 1, 0, 0 );
	float4 Tile2 = float4( 1, 1, 0, 0 );
	float4 Tile3 = float4( 1, 1, 0, 0 );
	float4 RemapMin0 = float4( 0, 0, 0, 0 );
	float4 RemapMin1 = float4( 0, 0, 0, 0 );
	float4 RemapMin2 = float4( 0, 0, 0, 0 );
	float4 RemapMin3 = float4( 0, 0, 0, 0 );
	float4 RemapMax0 = float4( 1, 1, 1, 1 );
	float4 RemapMax1 = float4( 1, 1, 1, 1 );
	float4 RemapMax2 = float4( 1, 1, 1, 1 );
	float4 RemapMax3 = float4( 1, 1, 1, 1 );
	float Layer0NormalScale = 1;
	float Layer1NormalScale = 1;
	float Layer2NormalScale = 1;
	float Layer3NormalScale = 1;
	float Smoothness = 0;

	float3 LayerColor( SurfaceInput<Varyings> i, MaterialTexture2D texture, float4 tile, float4 remapMin, float4 remapMax, float2 uv )
	{
		float2 layerUv = (uv + tile.zw) / tile.xy;
		return i.Sample( texture, layerUv ).rgb * (remapMax.rgb - remapMin.rgb) + remapMin.rgb;
	}

	float3 DecodeLayerNormal( SurfaceInput<Varyings> i, MaterialTexture2D texture, float4 tile, float scale, float2 uv )
	{
		float2 layerUv = (uv + tile.zw) / tile.xy;
		float4 packed = i.Sample( texture, layerUv );
		return ComputeNormalFromRGTexture( float2( packed.r * packed.a, packed.g ) ) * float3( scale, scale, 1 );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		// Uv carries the terrain's local coordinates in metres.
		float2 uv = i.Uv;
		float4 weights = UseSplat ? i.Sample( SplatMap, uv / TerrainSize.xy ) : float4( 1, 0, 0, 0 );
		weights /= max( weights.r + weights.g + weights.b + weights.a, 1e-4 );

		float3 c0 = LayerColor( i, Layer0Color, Tile0, RemapMin0, RemapMax0, uv );
		float3 c1 = LayerColor( i, Layer1Color, Tile1, RemapMin1, RemapMax1, uv );
		float3 c2 = LayerColor( i, Layer2Color, Tile2, RemapMin2, RemapMax2, uv );
		float3 c3 = LayerColor( i, Layer3Color, Tile3, RemapMin3, RemapMax3, uv );
		o.Albedo = (c0 * weights.r + c1 * weights.g + c2 * weights.b + c3 * weights.a) * i.VertexTint.rgb;

		float3 n0 = Layer0NormalIsSet ? DecodeLayerNormal( i, Layer0Normal, Tile0, Layer0NormalScale, uv ) : float3( 0, 0, 1 );
		float3 n1 = Layer1NormalIsSet ? DecodeLayerNormal( i, Layer1Normal, Tile1, Layer1NormalScale, uv ) : float3( 0, 0, 1 );
		float3 n2 = Layer2NormalIsSet ? DecodeLayerNormal( i, Layer2Normal, Tile2, Layer2NormalScale, uv ) : float3( 0, 0, 1 );
		float3 n3 = Layer3NormalIsSet ? DecodeLayerNormal( i, Layer3Normal, Tile3, Layer3NormalScale, uv ) : float3( 0, 0, 1 );
		float3 blended = n0 * weights.r + n1 * weights.g + n2 * weights.b + n3 * weights.a;
		o.Normal = i.ToWorld( normalize( blended ) );

		o.Opacity = i.VertexTint.a;
		o.Metalness = 0;
		o.Roughness = 1 - Smoothness;
	}
}
