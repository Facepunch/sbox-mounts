import sbox.surface.v1;

public struct CablePaint
{
	public float4 Weight : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "AnimatesVertices" )]
public struct PowerCables : ISurface
{
	typealias Varyings = CablePaint;
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D WindAnimationTexture;
	float WindAnimationAmplitudeX = 1;
	float WindAnimationAmplitudeY = 1;
	float WindAnimationAmplitudeZ = 1;
	float WindAnimationRate = 1;
	float WindAnimationVarianceInSpace = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;

	float Wave( float phase )
	{
		return WindAnimationTexture.Get().SampleLevel( g_MaterialFiltering, float2( phase, 0.5 ), 0 ).r;
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		float3 phase = WindAnimationRate * ( v.Time + WindAnimationVarianceInSpace * v.Position * float3( 0.31, 0.23, 0.13 ) );
		v.Position += paint.Weight.r * float3( Wave( phase.x ) * WindAnimationAmplitudeX,
			Wave( phase.y ) * WindAnimationAmplitudeY, Wave( phase.z ) * WindAnimationAmplitudeZ );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float4 color = i.SampleGrad( Color, uv, dx, dy );
		float3 normal = i.SampleGrad( Normal, uv, dx, dy ).rgb;
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Metalness = color.a;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.AmbientOcclusion = i.SampleGrad( AmbientOcclusion, uv, dx, dy ).r;
	}
}
