import sbox.surface.v1;
public struct TerrainVertex
{
	float3 Position : POSITION;
	float3 Normal : NORMAL;
	float2 PaintUV : TEXCOORD0;
	float4 Lighting : COLOR0;
}

public struct TerrainCoordinates
{
	float3 Position;
}

[Features( FeatureSet.None )]
public struct PaintedTerrain : ISurface
{
	typealias VertexInput = TerrainVertex;
	typealias Varyings = TerrainCoordinates;
	int g_nLayerCount;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState PaintSampler;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState LayerSampler;
	[Srgb] Texture2D g_tLayer0;
	Texture2D g_tMask0;
	float4 g_vLayerU0;
	float4 g_vLayerV0;
	[Srgb] Texture2D g_tLayer1;
	Texture2D g_tMask1;
	float4 g_vLayerU1;
	float4 g_vLayerV1;
	[Srgb] Texture2D g_tLayer2;
	Texture2D g_tMask2;
	float4 g_vLayerU2;
	float4 g_vLayerV2;
	[Srgb] Texture2D g_tLayer3;
	Texture2D g_tMask3;
	float4 g_vLayerU3;
	float4 g_vLayerV3;
	[Srgb] Texture2D g_tLayer4;
	Texture2D g_tMask4;
	float4 g_vLayerU4;
	float4 g_vLayerV4;
	[Srgb] Texture2D g_tLayer5;
	Texture2D g_tMask5;
	float4 g_vLayerU5;
	float4 g_vLayerV5;
	[Srgb] Texture2D g_tLayer6;
	Texture2D g_tMask6;
	float4 g_vLayerU6;
	float4 g_vLayerV6;
	[Srgb] Texture2D g_tLayer7;
	Texture2D g_tMask7;
	float4 g_vLayerU7;
	float4 g_vLayerV7;

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput s, out Varyings values )
	{
		SurfaceVertex o = {};
		o.Position = mul( s.ObjectToWorld, float4( v.Position, 1 ) );
		o.Normal = normalize( mul( (float3x3)s.ObjectToWorld, v.Normal ) );
		o.Uv = v.PaintUV;
		o.VertexTint = float4( SrgbGammaToLinear( v.Lighting.rgb ), v.Lighting.a );
		values.Position = v.Position;
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 color = 0;
		float remaining = 1;
#define PAINT( N ) \
	if ( g_nLayerCount > N && remaining > 0 ) \
	{ \
		float weight = N == 0 ? 1 : i.Sample( g_tMask##N, i.Uv, PaintSampler ).r; \
		if ( weight > 0 ) \
		{ \
			float2x3 mapping = float2x3( g_vLayerU##N.xyz, g_vLayerV##N.xyz ); \
			float2 uv = mul( mapping, i.Varyings.Position ) + float2( g_vLayerU##N.w, g_vLayerV##N.w ); \
			color += remaining * weight * g_tLayer##N.SampleGrad( LayerSampler, uv, \
				mul( mapping, i.VaryingsDdx.Position ), mul( mapping, i.VaryingsDdy.Position ) ).rgb; \
			remaining *= 1 - weight; \
		} \
	}
		PAINT( 7 )
		PAINT( 6 )
		PAINT( 5 )
		PAINT( 4 )
		PAINT( 3 )
		PAINT( 2 )
		PAINT( 1 )
		PAINT( 0 )
		o.Albedo = color;
		o.Emission = color * i.VertexTint.rgb;
		o.AmbientOcclusion = 0;
		o.Normal = i.Normal;
		o.Roughness = 1;
	}
}
