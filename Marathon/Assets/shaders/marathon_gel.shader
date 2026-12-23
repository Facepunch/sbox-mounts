// Rounds in flight, the Biotoxic Disinjector's beam, grenades and bursts. Shapes and tints are the game's own
// textures and shader numbers; Game/GlowDrawing.cs makes the quads. See docs/effects.md.
// HEADER: Description = "Marathon gel and bolts";

import sbox.pass.v1;

struct GelVertex
{
	float3 Position : POSITION;
	float4 Uv : TEXCOORD0;
};

struct GelVaryings
{
	float2 Uv : TEXCOORD0;
	float4 Position : SV_Position;
};

// Kind: 0 glow, 1 strand along a ribbon, 2 splash of gel, 3 streak, 4 a picture in light, 5 a picture in something wet
[Attribute( "GelShape" )] Texture2D Shape;
[Attribute( "GelWarp" )] Texture2D Warp;
[Attribute( "GelTint" )] float4 TintFade;
[Attribute( "GelScroll" )] float4 Scroll;   // shape: repeats along the ribbon, offset   warp: repeats, offset
[Attribute( "GelMode" )] float4 Mode;       // kind, how far the warp pushes, 1 to fade towards the tail

// Each pixel holds the nearest and the farthest of what is behind it, in the viewport's own range.
[Attribute( "DepthChainDownsample" )] Texture2D SceneDepth;

[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState Wrap;

/// How much farther than this the scene is. Depth is reversed: distance goes as one over it, and
/// open sky holds 0. The position's own w is one over its distance.
float Behind( float4 at )
{
	float scene = SceneDepth.Load( int3( at.xy, 0 ) ).r - g_flViewportMinZ, own = at.z - g_flViewportMinZ;
	return scene > 0.0000001 ? ( own / scene - 1 ) / at.w : 1000;
}

[shader( "vertex" )]
GelVaryings MainVs( GelVertex i )
{
	GelVaryings o;
	o.Position = Position3WsToPs( i.Position );
	o.Uv = i.Uv.xy;
	return o;
}

[Blend( BlendMode.Premultiplied ), NoDepthWrite, TwoSided]
[shader( "pixel" )]
float4 MainPs( GelVaryings i ) : SV_Target0
{
	float3 Tint = TintFade.rgb;
	float Fade = TintFade.a, Kind = Mode.x, Bend = Mode.y;
	float2 middle = i.Uv - 0.5;
	float light;
	float cover = 0;
	if ( Kind < 0.5 )
	{
		// The game's flash: a round glow, squared, pushed about by noise.
		float2 n = Warp.Sample( Wrap, i.Uv * Scroll.zz + Scroll.ww ).ra - 0.5;
		float r = saturate( 1 - length( middle + n * Bend ) * 2 );
		light = r * r * saturate( 1 - length( middle ) * 2 );
	}
	else if ( Kind < 1.5 )
	{
		float2 n = Warp.Sample( Wrap, float2( i.Uv.x * Scroll.z + Scroll.w, i.Uv.y ) ).rg - 0.5;
		float2 uv = float2( i.Uv.x * Scroll.x + Scroll.y, saturate( i.Uv.y + n.y * Bend ) );
		light = Shape.Sample( Wrap, uv ).r * saturate( ( 0.5 - abs( middle.y ) ) * 8 ) * lerp( 1, i.Uv.x, Mode.z );
	}
	else if ( Kind < 2.5 )
	{
		// Gel: cells that are eaten away as it ages.
		float cells = Shape.Sample( Wrap, i.Uv * Scroll.x + Scroll.yz ).r;
		float r = saturate( 1 - length( middle ) * 2 );
		light = saturate( ( cells + r - 1.6 + Fade * 1.2 ) * 3 ) * saturate( r * 4 );
		cover = light * 0.6;
	}
	else if ( Kind > 4.5 )
	{
		float shape = Shape.Sample( Wrap, i.Uv ).r;
		cover = saturate( ( shape - ( 1 - Fade ) * 0.6 ) * 4 );
		light = cover * ( 0.45 + 0.55 * shape );
	}
	else if ( Kind > 3.5 )
	{
		float shape = saturate( Shape.Sample( Wrap, i.Uv ).r - ( 1 - Fade ) * 0.35 );
		light = shape;
		// Hottest where it is brightest; the last of the ramp is the blue of the very middle.
		if ( Bend > 0.5 ) Tint *= Warp.SampleLevel( Wrap, float2( clamp( shape * ( 0.35 + 0.65 * Fade ) * 1.1, 0.01, 0.97 ), 0.5 ), 0 ).rgb;
	}
	else
	{
		float across = saturate( 1 - abs( middle.y ) * 2 );
		light = across * across * i.Uv.x;
	}

	float gap = Behind( i.Position );
	light *= saturate( gap * 0.2 );
	return float4( Tint * light * Fade, cover * Fade );
}
