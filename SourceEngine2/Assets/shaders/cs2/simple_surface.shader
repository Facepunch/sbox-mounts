import sbox.surface.v1;
#include "surface_layers.slangh"

public struct SimplePaint
{
	public float2 Primary;
	public float4 Tint : COLOR0;
	public float HasColor : HAS_COLOR0;
}

[VertexLayout( VertexLayout.Standard ), StreamWhen( Stream.Color, PaintVertexColors ), ShaderFlag( "NeedsLightProbe" )]
public struct SimpleSurface : ISurface
{
	typealias Varyings = SimplePaint;

	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	[Feature] bool MetalnessTexture;
	[Feature] bool PaintVertexColors;
	[Feature, TwoSided] bool RenderBackfaces;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float Metalness;
	bool FogEnabled = true;
	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float TexCoordRotation;
	float2 TexCoordScrollSpeed;

	public void Vertex( inout WorldVertexInput v, inout SimplePaint paint )
	{
		paint.Primary = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset + TexCoordScrollSpeed * v.Time;
		if ( !PaintVertexColors || paint.HasColor == 0 ) paint.Tint = 1;
	}

	public void Evaluate( SurfaceInput<SimplePaint> i, inout SurfaceOutput o )
	{
		float2 uv = i.Varyings.Primary;
		float4 color = i.Sample( Color, uv );
		float3 packed = i.Sample( Normal, uv ).rgb;
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount ) * i.Varyings.Tint.rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		o.Roughness = packed.b;
		o.Metalness = MetalnessTexture ? color.a : Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;
		o.Opacity = i.VertexTint.a * i.Varyings.Tint.a;
		o.Fog = FogEnabled;
	}
}
