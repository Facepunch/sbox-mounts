import sbox.post.v1;

// Underwater screen effect while the camera is below the sea surface: wavy distortion with slight colour
// dispersion, a blue-green tint and fog that thickens toward the screen edges, and a vignette. Modelled on the
// engine's water/underwater.shader.
public struct TowerUniteUnderwater : IPostProcess
{
	float Strength = 1;
	float EffectTime;
	float FogAmount = 0.82;
	float3 FogColor = float3( 0.01, 0.07, 0.14 );
	float3 Tint = float3( 0.5, 0.82, 1.0 );
	float Vignette = 0.35;

	public float4 Shade( PostInput i )
	{
		float aspect = g_vViewportSize.x / max( g_vViewportSize.y, 1 );
		float2 uv = i.Uv;
		float2 p = ( uv - 0.5 ) * float2( aspect, 1 );
		float t = EffectTime;

		float a = dot( p, float2( 9, 5 ) ) + t * 0.8;
		float b = dot( p, float2( -6, 11 ) ) - t * 0.63;
		float c = dot( p, float2( 15, -7 ) ) + t * 1.1;
		float2 flow = float2( sin( a ) + 0.5 * sin( b ), cos( b ) + 0.5 * cos( c ) ) / 1.5;

		// Fade the distortion at the border so the edges do not stretch.
		float peripheral = saturate( dot( uv - 0.5, uv - 0.5 ) * 4 );
		float border = min( min( uv.x, 1 - uv.x ), min( uv.y, 1 - uv.y ) );
		float envelope = smoothstep( 0, 0.06, border ) * ( 0.4 + 0.6 * peripheral );
		float2 offset = flow * float2( 1 / aspect, 1 ) * ( 0.012 * Strength * envelope );
		float2 warped = clamp( uv + offset, 0.001, 0.999 );
		float2 dispersion = p * float2( 1 / aspect, 1 ) * ( 0.0012 * Strength * peripheral * envelope );

		float3 color;
		color.r = i.SceneColor( clamp( warped + dispersion, 0.001, 0.999 ) ).r;
		color.g = i.SceneColor( warped ).g;
		color.b = i.SceneColor( clamp( warped - dispersion, 0.001, 0.999 ) ).b;

		color = lerp( color * Tint, FogColor, FogAmount * ( 0.6 + 0.4 * peripheral ) );
		color *= 1.0 - Vignette * smoothstep( 0.25, 1.0, dot( p, p ) );
		return float4( color, 1 );
	}
}
