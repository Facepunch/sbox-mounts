import sbox.surface.v1;
#include "surface_layers.slangh"

[VertexLayout( VertexLayout.Common ), Translucent, NoDepthWrite, Blend( BlendMode.Mod2x ),
	ShaderFlag( "overlay" ), ShaderFlag( "DoNotCastShadows" )]
public struct DecalModulate : ISurface
{
	[Srgb( false )] Texture2D Color;
	float AlphaTestReference;
	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float TexCoordRotation;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = RotateTextureUv( ( i.Uv - TexCoordCenter ) * TexCoordScale, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset;
		float4 decal = i.Sample( Color, uv );
		clip( decal.a - AlphaTestReference );
		o.Albedo = decal.rgb;
		o.Opacity = decal.a;
		o.Unlit = true;
		o.OverlayMode = 3;
	}
}
