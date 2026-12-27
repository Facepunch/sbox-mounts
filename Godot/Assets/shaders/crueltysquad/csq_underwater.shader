// The view with your head under water (PaletteLimiter.shader's water): it sways, red is halved and blue doubled, and each
// colour goes in 16 steps. Drawn by CrueltySquadUnderwater.
// HEADER: Description = "Cruelty Squad underwater";

import sbox.post.v1;

public struct CrueltySquadUnderwaterView : IPostProcess
{
	public float4 Shade( PostInput i )
	{
		float2 uv = (i.Position.xy - g_vViewportOffset.xy) * g_vInvViewportSize.xy;

		// Godot's screen goes up from the bottom.
		float up = 1 - uv.y;
		float2 sway = float2( cos( up * 2 + g_flTime ) * 0.02, -sin( uv.x * 4 + g_flTime ) * 0.03 );
		float4 scene = i.Scene( uv + sway );

		// The game does this to the finished picture's own values, not linear light.
		float3 color = SrgbLinearToGamma( saturate( scene.rgb ) );
		color = floor( color * 255.0 / 16.0 ) * 16.0 / 255.0 * float3( 0.5, 1, 2 );
		return float4( SrgbGammaToLinear( saturate( color ) ), scene.a );
	}
}
