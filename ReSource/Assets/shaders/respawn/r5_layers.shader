// Apex Legends (R5) layered sky cubemap & scrolling Fresnel dome shader (r5_layers.shader).
// Dedicated R5 shader separated cleanly from Titanfall 2's r2_layers.shader.
import sbox.surface.v1;

#include "sbox/engine.slangh"

[VertexLayout( VertexLayout.Common )]
public struct R5Layers : ISurface
{
	[Srgb] Texture2D Color;
	[Srgb] Texture2D Texture2;
	[Srgb] TextureCube Texture2Cube;

	[Feature, Blend( BlendMode.Premultiplied )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool DoubleSided;
	[Feature, ParameterKey( "Texture2Cube" )] bool UseTexture2Cube;

	float3 Layer1Color = 1;
	float3 Layer2Color = 1;
	float3 Layer1Fresnel = 1;
	float3 Layer2Fresnel = 1;
	// Apex Legends layer 1 UV scale/scroll and edge-power Fresnel (proven from DXIL 7E74B8B4544C1406)
	float4 Layer1UvRotScale = float4( 1, 0, 0, 1 );
	float3 Layer1UvTranslate = 0;
	float Layer1EdgePower = 0;
	bool FogEnabled = true;

	float Fresnel( float3 fresnel, float facing )
	{
		return lerp( fresnel.y, fresnel.z, pow( facing, fresnel.x ) );
	}

	float3 Layers( SurfaceInput i )
	{
		float3 view = -i.View;
		float facing = saturate( abs( dot( i.Normal, view ) ) );
		float2 uv1 = float2( dot( i.Uv, Layer1UvRotScale.xy ), dot( i.Uv, Layer1UvRotScale.zw ) )
			+ Layer1UvTranslate.xy * ( Layer1UvTranslate.z > 0.5 ? i.Time : 1.0 );
		float f1 = Layer1EdgePower > 0.5
			? max( 0.0, lerp( Layer1Fresnel.y, Layer1Fresnel.z, pow( saturate( 1.0 - facing ), Layer1Fresnel.x ) ) )
			: Fresnel( Layer1Fresnel, facing );
		float3 layer2 = UseTexture2Cube ? i.Sample( Texture2Cube, view ).rgb : i.Sample( Texture2, i.Uv ).rgb;
		return i.Sample( Color, uv1 ).rgb * Layer1Color * f1
			+ layer2 * Layer2Color * Fresnel( Layer2Fresnel, facing );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Albedo = 0;
		o.Emission = Layers( i );
		o.Opacity = Translucent && !Additive ? 0 : 1;
		o.Unlit = true;
		o.Additive = Additive;
		o.Fog = FogEnabled;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		float3 color = Layers( i );
		if ( FogEnabled && lighting.FogEnabled() )
		{
			if ( Additive )
				color *= Fog::Transmittance( i.Position, i.ScreenPosition.xy );
			else
				color = Fog::Apply( i.Position, i.ScreenPosition.xy, color );
		}
		color = any( isnan( color ) || isinf( color ) ) ? 0 : clamp( color, 0.0, 64.0 );
		return float4( color, Translucent && !Additive ? 0 : 1 );
#else
		return 0;
#endif
	}
}
