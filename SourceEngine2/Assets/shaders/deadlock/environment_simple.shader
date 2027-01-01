import sbox.surface.v1;

#include "lightmap.slangh"

public struct SimpleVaryings
{
	public float2 LightmapUv : TEXCOORD3;
	public float4 Paint : COLOR0;
	public float HasPaint : HAS_COLOR0;
	public float4 Surface : TEXCOORD4;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" )]
public struct EnvironmentSimple : ISurface
{
	typealias Varyings = SimpleVaryings;

	[Srgb] Texture2D Color;

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.Paint.rgb = lerp( 1.0, SrgbGammaToLinear( values.Paint.rgb ), values.HasPaint * values.Paint.a );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeWorld( i, i.Varyings.LightmapUv, lighting, o );
	}

	// Roughness, metalness, self illumination and the model tint amount are painted on the vertices.
	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float4 surface = i.Varyings.Surface;
		float3 tint = lerp( 1.0, i.VertexTint.rgb, surface.w ) * i.Varyings.Paint.rgb;
		o.Albedo = color.rgb * lerp( 1.0, tint, color.a );
		o.Roughness = surface.x;
		o.Metalness = surface.y;
		o.Emission = o.Albedo * surface.z;
	}
}
