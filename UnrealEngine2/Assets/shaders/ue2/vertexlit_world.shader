import sbox.surface.v1;

public struct PlacedVertex
{
	float3 Position : POSITION;
	float3 Normal : NORMAL;
	float4 UV : TEXCOORD0;
}

public struct BakedLighting { float3 Color; }

[Features( FeatureSet.None )]
public struct VertexLitWorld : ISurface
{
	typealias VertexInput = PlacedVertex;
	typealias Varyings = BakedLighting;

	Texture2D g_tColor;
	[Attribute( "g_tPlacedLighting" )] Texture2D g_tPlacedLighting;
	[Attribute( "g_nLightOffset" )] int g_nLightOffset;
	[Attribute( "g_vZoneAmbient" )] float3 g_vZoneAmbient;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState DiffuseSampler;

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput s, out Varyings values )
	{
		uint index = g_nLightOffset + uint( v.UV.z );
		values.Color = saturate( g_tPlacedLighting.Load( int3( index % 1024, index / 1024, 0 ) ).rgb + g_vZoneAmbient );
		SurfaceVertex o = {};
		o.Position = mul( s.ObjectToWorld, float4( v.Position, 1 ) );
		o.Normal = normalize( mul( (float3x3)s.ObjectToWorld, v.Normal ) );
		o.Uv = v.UV.xy;
		o.VertexTint = 1;
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 color = i.Sample( g_tColor, i.Uv, DiffuseSampler ).rgb;
		o.Albedo = SrgbGammaToLinear( color );
		o.Emission = SrgbGammaToLinear( saturate( 2 * color * i.Varyings.Color ) );
		o.AmbientOcclusion = 0;
		o.Normal = i.Normal;
		o.Roughness = 1;
	}
}
