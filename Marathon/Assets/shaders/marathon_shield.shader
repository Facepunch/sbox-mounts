// The assault trooper's hard-light shield: the game's own material for the flat sheet, redone from its shader.
// Game/EnemyShield.cs hands it the game's geometry and fills in the values. See docs/enemies.md.
// HEADER: Description = "Marathon shield";

import sbox.pass.v1;

struct ShieldVertex
{
	float3 Position : POSITION;
	float3 Normal : NORMAL;
	float4 Uv : TEXCOORD0;    // uv, how much of an edge it is
	float4 Place : TEXCOORD1; // from the middle of the weak point, in metres in the robot's axes
};

struct ShieldVaryings
{
	float4 Uv : TEXCOORD0;
	float3 Place : TEXCOORD1;
	float3 World : TEXCOORD2;
	float3 Normal : TEXCOORD3;
	float4 Position : SV_Position;
};

[Attribute( "ShieldWarp" )] Texture2D Warp;
[Attribute( "ShieldPattern" )] Texture2D Pattern;
[Attribute( "ShieldStripes" )] Texture2D Stripes;
[Attribute( "ShieldGrain" )] Texture2D Grain;
[Attribute( "ShieldPatches" )] Texture2D Patches;
[Attribute( "ShieldWear" )] Texture2D Wear;
[Attribute( "ShieldBehind" )] Texture2D Behind; // the picture so far
[Attribute( "ShieldEye" )] float3 Eye;
[Attribute( "ShieldTime" )] float Seconds;
[Attribute( "ShieldAlarm" )] float Alarm; // red, with stripes running over it
[Attribute( "ShieldGone" )] float Gone;   // what the pattern has to beat to be there: -0.1 whole, 1 and up gone

[Attribute( "DepthChainDownsample" )] Texture2D SceneDepth;

[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState Wrap;
[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState Edge;

/// How much farther than this the scene is. Depth is reversed: distance goes as one over it, and
/// open sky holds 0. The position's own w is one over its distance.
float Past( float4 at )
{
	float scene = SceneDepth.Load( int3( at.xy, 0 ) ).r - g_flViewportMinZ, own = at.z - g_flViewportMinZ;
	return scene > 0.0000001 ? ( own / scene - 1 ) / at.w : 1000;
}

[shader( "vertex" )]
ShieldVaryings MainVs( ShieldVertex i )
{
	ShieldVaryings o;
	o.Position = Position3WsToPs( i.Position );
	o.World = i.Position;
	o.Normal = i.Normal;
	o.Uv = i.Uv;
	o.Place = i.Place.xyz;
	return o;
}

[Blend( BlendMode.Premultiplied ), NoDepthWrite, TwoSided]
[shader( "pixel" )]
float4 MainPs( ShieldVaryings i ) : SV_Target0
{
	float2 uv = i.Uv.xy;
	float3 view = normalize( Eye - i.World ), normal = normalize( i.Normal );
	float facing = dot( view, normal );

	float2 warp = Warp.Sample( Wrap, uv + 0.5 ).rg - 0.5;
	float pattern = Pattern.Sample( Wrap, uv * float2( 1.35, 1.17 ) + float2( 0.325, 0.465 ) + warp * 0.1 ).r;
	clip( pattern + Wear.Sample( Wrap, uv * 0.75 ).r - Gone );

	// The grain lies a little behind the surface, so it shifts as you walk past.
	float3 px = ddx( i.World ), py = ddy( i.World );
	float2 ux = ddx( uv ), uy = ddy( uv );
	float turn = ux.x * uy.y - uy.x * ux.y;
	turn = turn < 0 ? -1 : 1;
	float3 along = normalize( (px * uy.y - py * ux.y) * turn + 1e-6 ), down = normalize( (py * ux.x - px * uy.x) * turn + 1e-6 );
	float deep = abs( facing ) < 0.05 ? (facing < 0 ? -0.05 : 0.05) : facing;
	float grain = 0.25 * Grain.Sample( Wrap, (uv - 0.015 * float2( dot( view, along ), dot( view, down ) ) / deep) * float2( 12, 18 ) ).r;

	// Frosted: what is behind, bent and blurred, in the light's own colour.
	uint wide, high;
	Behind.GetDimensions( wide, high );
	float2 at = i.Position.xy / float2( wide, high ) + warp * 0.025;
	float behind = 0;
	for ( int x = -1; x <= 1; x++ )
		for ( int y = -1; y <= 1; y++ )
			behind += dot( Behind.SampleLevel( Edge, at + float2( x, y ) * 0.0075, 0 ).rgb, float3( 0.3, 0.59, 0.11 ) ) / 9;

	// Brighter where it cuts into something, along its edges, and just outside the weak point.
	float gap = Past( i.Position ) * 0.0254;
	float touch = 3 * saturate( 1 - 10 * abs( gap ) );
	float off = saturate( 2 * length( max( abs( i.Place.yz ) - 0.1, 0 ) ) );
	float frame = off <= 0 ? 0 : saturate( pow( off, 0.001 ) * pow( max( 1.05 - 1.05 * off, 0 ), 32 ) );
	float patches = saturate( 5 * Patches.Sample( Wrap, uv * float2( 1.5, 3 ) ).r - 2.6 ) + 0.1;
	float middle = saturate( 1 - 1.6667 * abs( uv.x - 0.5 ) );
	float bright = 1 + touch + 9 * saturate( facing * facing * 6.6667 ) * (frame + saturate( i.Uv.z )) + middle * patches * 0.375;

	float light = bright * (min( behind, 1 ) + grain) + Stripes.Sample( Wrap, float2( 2 * pattern + frac( Seconds ), 0 ) ).r * 3 * Alarm * pattern;
	// The game has 3 here and then the light of the place; 1 stands for both.
	float3 color = clamp( light * lerp( float3( 0.6795, 0.7529, 1 ), float3( 1, 0.0227, 0.1163 ), Alarm ), 0, 4 );
	float alpha = saturate( middle * patches + 0.2 );
	return float4( color * alpha, alpha );
}
