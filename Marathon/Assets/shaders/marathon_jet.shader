// The robots' jets: the game's two jet materials (a ring of light at the nozzle and the flame), redone from
// their own shaders. Game/EnemyJets.cs makes the quads and fills in the values. See docs/effects.md.
// HEADER: Description = "Marathon jets";

import sbox.pass.v1;

struct JetVertex
{
	float3 Position : POSITION;
	float4 Uv : TEXCOORD0;
};

struct JetVaryings
{
	float2 Uv : TEXCOORD0;
	float4 Position : SV_Position;
};

[Attribute( "JetFirst" )] Texture2D First;   // ring: the glow     flame: its shape
[Attribute( "JetSecond" )] Texture2D Second; // ring: streaks      flame: a soft cone
[Attribute( "JetNoise" )] Texture2D Noise;   // flame: what it wobbles by; its two channels are in red and alpha
[Attribute( "JetRing" )] float Ring;
[Attribute( "JetBright" )] float Bright;
[Attribute( "JetFade" )] float Fade;
[Attribute( "JetScroll" )] float4 Scroll;    // scale, offset
[Attribute( "JetWobble" )] float Wobble;
[Attribute( "JetErode" )] float2 Erode;      // start, power
[Attribute( "JetSteps" )] float3 Steps;      // where the three blends between colours begin
[Attribute( "JetSlopes" )] float3 Slopes;    // and one over how wide they are
[Attribute( "JetStops" )] float3 Stops;      // and where each hands over to the next

// Each pixel holds the nearest and the farthest of what is behind it, in the viewport's own range.
[Attribute( "DepthChainDownsample" )] Texture2D SceneDepth;

[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState Wrap;
[Sampler( Filter.Anisotropic, Address.Clamp )] SamplerState Clamped;

/// How much farther than this the scene is. Depth is reversed: distance goes as one over it, and
/// open sky holds 0. The position's own w is one over its distance.
float Behind( float4 at )
{
	float scene = SceneDepth.Load( int3( at.xy, 0 ) ).r - g_flViewportMinZ, own = at.z - g_flViewportMinZ;
	return scene > 0.0000001 ? ( own / scene - 1 ) / at.w : 1000;
}

[shader( "vertex" )]
JetVaryings MainVs( JetVertex i )
{
	JetVaryings o;
	o.Position = Position3WsToPs( i.Position );
	o.Uv = i.Uv.xy;
	return o;
}

[Blend( BlendMode.Premultiplied ), NoDepthWrite, TwoSided]
[shader( "pixel" )]
float4 MainPs( JetVaryings i ) : SV_Target0
{
	if ( Ring > 0.5 )
	{
		float glow = First.Sample( Clamped, i.Uv ).r * Second.Sample( Wrap, i.Uv * Scroll.xy + Scroll.zw ).r;
		float mask = saturate( 4 * saturate( ceil( Erode.x ) ) * glow - 1.5 );
		return float4( float3( 1, 0.01161, 0.10224 ) * mask * Bright, 0 );
	}

	float2 n = Noise.Sample( Wrap, Scroll.zw + Scroll.xy * i.Uv ).ra;
	float shape = max( 0, First.Sample( Clamped, ( n - 0.5 ) * Wobble + i.Uv ).r );
	shape *= shape;
	float worn = pow( max( shape, 1e-5 ), Erode.y );
	float alpha = saturate( ( worn - Erode.x ) * worn );

	const float3 green = float3( 0.1669, 0.6824, 0.1008 ), blue = float3( 0, 0.351, 1 ), red = float3( 1, 0.1982, 0.0629 ), orange = float3( 1, 0.5713, 0.3118 );
	float g = saturate( 0.3 * Second.Sample( Clamped, float2( i.Uv.x * 0.9, i.Uv.y ) ).r + shape );
	float3 color = green;
	if ( g >= Stops.x ) color = lerp( green, blue, saturate( ( g - Steps.x ) * Slopes.x ) );
	if ( g >= Stops.y ) color = lerp( blue, red, saturate( ( g - Steps.y ) * Slopes.y ) );
	if ( g >= Stops.z ) color = lerp( red, orange, saturate( ( g - Steps.z ) * Slopes.z ) );

	// Softens over the last half metre before something solid.
	float gap = Behind( i.Position );
	alpha *= Fade * saturate( gap * 0.0254 * 2 );
	return float4( color * Bright * alpha, alpha );
}
