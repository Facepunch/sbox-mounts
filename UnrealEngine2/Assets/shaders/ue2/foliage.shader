import sbox.surface.v1;

public struct FoliageVertex
{
	float3 Position : POSITION;
	float3 Normal : NORMAL;
	float2 Uv : TEXCOORD0;
}

[Features( FeatureSet.None )]
public struct TerrainFoliage : ISurface
{
	typealias VertexInput = FoliageVertex;
	typealias Varyings = NoVaryings;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool TwoSided;
	Texture2D g_tColor;
	[Attribute( "PlantLighting" )] Texture2D PlantLighting;
	[Attribute( "PlantFade" )] float2 PlantFade;
	float AlphaTestReference = 0.5;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState ColorSampler;

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput s, out Varyings values )
	{
		SurfaceVertex o = {};
		o.Position = mul( s.ObjectToWorld, float4( v.Position, 1 ) );
		o.Normal = normalize( mul( (float3x3)s.ObjectToWorld, v.Normal ) );
		o.Uv = v.Uv;
		float3 origin = mul( s.ObjectToWorld, float4( 0, 0, 0, 1 ) );
		float distanceToPlant = distance( origin, s.Camera );
		o.VertexTint = PlantLighting.Load( int3( s.InstanceId % 256, s.InstanceId / 256, 0 ) );
		o.VertexTint.a *= saturate( (PlantFade.y - distanceToPlant) / max( PlantFade.y - PlantFade.x, 0.001 ) );
		values = {};
		return o;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( g_tColor, i.Uv, ColorSampler );
		o.Emission = SrgbGammaToLinear( color.rgb * i.VertexTint.rgb );
		o.AmbientOcclusion = 0;
		o.Albedo = 0;
		o.Opacity = color.a * i.VertexTint.a;
		o.AlphaTestReference = AlphaTestReference;
		o.Normal = i.Normal;
		o.Roughness = 1;
	}
}
