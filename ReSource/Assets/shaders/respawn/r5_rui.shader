// Apex Legends (R5) gun & prop RUI canvas shader (r5_rui.shader).
// Dedicated R5 shader separated cleanly from Titanfall 2's r2_rui.shader.
import sbox.surface.v1;

#include "sbox/engine.slangh"

[VertexLayout( VertexLayout.Common ), Blend( BlendMode.Premultiplied ), NoDepthWrite]
public struct R5Rui : ISurface
{
	Texture2D Color;
	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 canvas = i.Sample( Color, i.Uv );
		o.Albedo = 0;
		o.Emission = canvas.rgb;
		o.Opacity = canvas.a;
		o.Unlit = true;
		o.Fog = false;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		float4 canvas = i.Sample( Color, i.Uv );
		float3 fog = FogEnabled && lighting.FogEnabled() ? Fog::Apply( i.Position, i.ScreenPosition.xy, 0 ) : 0;
		float3 col = fog * canvas.a + canvas.rgb;
		col = any( isnan( col ) || isinf( col ) ) ? 0 : clamp( col, 0.0, 2.5 );
		return float4( col, canvas.a );
#else
		return 0;
#endif
	}
}
