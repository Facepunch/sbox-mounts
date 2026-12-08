import sbox.surface.v1;

public struct WorldVertex
{
	float3 Position : POSITION;
	float3 Normal : NORMAL;
	float2 UV : TEXCOORD0;
	float2 LightmapUV : TEXCOORD1;
}

public struct LightmapCoordinates
{
	float2 UV;
}

[Features( FeatureSet.None )]
public struct LightmappedWorld : ISurface
{
	typealias VertexInput = WorldVertex;
	typealias Varyings = LightmapCoordinates;

	Texture2D g_tColor;
	Texture2D g_tBspLightmap;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState DiffuseSampler;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState LightmapSampler;

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput s, out Varyings uv )
	{
		SurfaceVertex o = {};
		o.Position = mul( s.ObjectToWorld, float4( v.Position, 1 ) );
		o.Normal = normalize( mul( (float3x3)s.ObjectToWorld, v.Normal ) );
		o.Uv = v.UV;
		uv.UV = v.LightmapUV;
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 color = i.Sample( g_tColor, i.Uv, DiffuseSampler ).rgb;
		float3 light = g_tBspLightmap.SampleGrad( LightmapSampler, i.Varyings.UV, i.VaryingsDdx.UV, i.VaryingsDdy.UV ).rgb;
		// The lightmap texture stage modulates by 2 in gamma space.
		o.Albedo = SrgbGammaToLinear( color );
		o.Emission = SrgbGammaToLinear( saturate( 2 * color * light ) );
		o.AmbientOcclusion = 0;
		o.Normal = i.Normal;
		o.Roughness = 1;
	}
}
