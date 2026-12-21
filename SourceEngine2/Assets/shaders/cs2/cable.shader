import sbox.surface.v1;
#include "sbox/view.slangh"

public struct CableVaryings
{
	public float2 Radius : TEXCOORD1;
	public float Coverage;
}

[VertexLayout( VertexLayout.Standard ), Blend( BlendMode.Alpha ), ShaderFlag( "NeedsLightProbe" )]
public struct Cable : ISurface
{
	typealias Varyings = CableVaryings;

	[Feature] bool ClampMinRadius;
	[Feature] bool Translucent;
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[ParameterKey( "Metalness" )] Texture2D MetalnessMap;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings cable )
	{
		cable.Coverage = 1;
		float radius = cable.Radius.x;
		if ( !ClampMinRadius || radius <= 0 ) return;

		float3 center = v.Position - radius * v.Normal;
		float depth = abs( Position3WsToPs( center ).w );
		float worldPerPixel = 2 * depth / ( abs( g_matViewToProjection[1][1] ) * g_vViewportSize.y );
		float expanded = max( radius, 1.2 * worldPerPixel );
		v.Position += v.Normal * (expanded - radius);
		cable.Coverage = max( 0.25, radius / expanded );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float3 packed = i.Sample( Normal, i.Uv ).rgb;
		float tintWeight = UseTintMask ? i.Sample( TintMask, i.Uv ).r : 1;
		o.Albedo = color.rgb * lerp( 1.0, i.VertexTint.rgb, tintWeight );
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		o.Roughness = packed.b;
		o.Metalness = Translucent ? i.Sample( MetalnessMap, i.Uv ).g : color.a;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv ).r;
		o.Opacity = ( Translucent ? color.a : 1 ) * i.VertexTint.a * i.Varyings.Coverage;
		o.Fog = FogEnabled;
	}

}
