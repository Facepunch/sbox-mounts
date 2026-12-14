import sbox.surface.v1;

public struct LightmapUvs
{
	public float2 LightmapUv : TEXCOORD3;
}

#include "lightmap.slangh"

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" )]
public struct EnvironmentSimple : ISurface
{
	typealias Varyings = LightmapUvs;

	[Srgb] Texture2D Color;

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeWorld( i, lighting, o );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		o.Albedo = color.rgb * lerp( 1.0, i.VertexTint.rgb, color.a );
	}
}
