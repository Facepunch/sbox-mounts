// Marathon's ground: up to four of the game's tiling textures laid flat over the world. The first lies
// everywhere; each of the others covers it as far as its channel of the blend map says.
// See GroundBake.cs, which finds the layers.
import sbox.surface.v1;

[Features( FeatureSet.Common ), VertexLayout( VertexLayout.Common )]
public struct MarathonGround : ISurface
{
	Texture2D Color0;
	Texture2D Color1;
	Texture2D Color2;
	Texture2D Color3;
	Texture2D Normal0;
	Texture2D Normal1;
	Texture2D Normal2;
	Texture2D Normal3;
	Texture2D Blend;

	float3 Tint0;
	float3 Tint1;
	float3 Tint2;
	float3 Tint3;
	float3 Offset0;
	float3 Offset1;
	float3 Offset2;
	float3 Offset3;
	float4 Channel1;
	float4 Channel2;
	float4 Channel3;
	float4 Repeats;    // a metre
	float4 HasNormal;
	float4 Sharp;      // whether a layer's height, in its colour's alpha, decides where it shows first
	float4 Smooth;
	float4 Metal;
	float Steep;       // laid on from the sides, for cliffs

	float Share( float blend, float height, float sharp )
	{
		float steep = saturate( (blend - 0.5 * (1.0 - height)) * 4.0 + 0.25 ) * saturate( blend * 8.0 );
		return lerp( blend, steep, sharp );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float3 p = i.Position / 39.37;
		float2 above = p.xy * float2( 1.0, -1.0 );
		bool alongY = abs( i.Normal.x ) > abs( i.Normal.y );
		float2 beside = alongY ? -p.yz : float2( p.x, -p.z );
		float side = Steep > 0.5 ? saturate( (0.78 - abs( i.Normal.z )) * 6.0 ) : 0.0;
		float4 blend = i.Sample( Blend, i.Uv );

		float4 color = i.Sample( Color0, above * Repeats.x );
		if ( Steep > 0.5 ) color = lerp( color, i.Sample( Color0, beside * Repeats.x ), side );
		float3 albedo = color.rgb * Tint0 + Offset0;
		float2 bump = i.Sample( Normal0, above * Repeats.x ).rg;
		if ( Steep > 0.5 ) bump = lerp( bump, i.Sample( Normal0, beside * Repeats.x ).rg, side );
		bump = HasNormal.x > 0.5 ? bump * 2.0 - 1.00392163 : float2( 0, 0 );
		float smooth = Smooth.x;
		float metal = Metal.x;

		color = i.Sample( Color1, above * Repeats.y );
		if ( Steep > 0.5 ) color = lerp( color, i.Sample( Color1, beside * Repeats.y ), side );
		float share = Share( dot( blend, Channel1 ), color.a, Sharp.y );
		albedo = lerp( albedo, color.rgb * Tint1 + Offset1, share );
		float2 more = i.Sample( Normal1, above * Repeats.y ).rg;
		if ( Steep > 0.5 ) more = lerp( more, i.Sample( Normal1, beside * Repeats.y ).rg, side );
		bump = lerp( bump, HasNormal.y > 0.5 ? more * 2.0 - 1.00392163 : float2( 0, 0 ), share );
		smooth = lerp( smooth, Smooth.y, share );
		metal = lerp( metal, Metal.y, share );

		color = i.Sample( Color2, above * Repeats.z );
		if ( Steep > 0.5 ) color = lerp( color, i.Sample( Color2, beside * Repeats.z ), side );
		share = Share( dot( blend, Channel2 ), color.a, Sharp.z );
		albedo = lerp( albedo, color.rgb * Tint2 + Offset2, share );
		more = i.Sample( Normal2, above * Repeats.z ).rg;
		if ( Steep > 0.5 ) more = lerp( more, i.Sample( Normal2, beside * Repeats.z ).rg, side );
		bump = lerp( bump, HasNormal.z > 0.5 ? more * 2.0 - 1.00392163 : float2( 0, 0 ), share );
		smooth = lerp( smooth, Smooth.z, share );
		metal = lerp( metal, Metal.z, share );

		color = i.Sample( Color3, above * Repeats.w );
		if ( Steep > 0.5 ) color = lerp( color, i.Sample( Color3, beside * Repeats.w ), side );
		share = Share( dot( blend, Channel3 ), color.a, Sharp.w );
		albedo = lerp( albedo, color.rgb * Tint3 + Offset3, share );
		more = i.Sample( Normal3, above * Repeats.w ).rg;
		if ( Steep > 0.5 ) more = lerp( more, i.Sample( Normal3, beside * Repeats.w ).rg, side );
		bump = lerp( bump, HasNormal.w > 0.5 ? more * 2.0 - 1.00392163 : float2( 0, 0 ), share );
		smooth = lerp( smooth, Smooth.w, share );
		metal = lerp( metal, Metal.w, share );

		// The directions the textures run in on the ground, or on the side that shows most.
		float3 across = side > 0.5 ? (alongY ? float3( 0, -1, 0 ) : float3( 1, 0, 0 )) : float3( 1, 0, 0 );
		float3 down = side > 0.5 ? float3( 0, 0, -1 ) : float3( 0, -1, 0 );
		across = normalize( across - i.Normal * dot( across, i.Normal ) + float3( 0, 0, 0.0001 ) );
		down = normalize( down - i.Normal * dot( down, i.Normal ) + float3( 0.0001, 0, 0 ) );
		float3 up = float3( bump, sqrt( saturate( 1.0 - dot( bump, bump ) ) ) );
		o.Normal = normalize( across * up.x + down * up.y + i.Normal * up.z );
		o.Albedo = albedo;
		o.Opacity = 1.0;
		o.Roughness = max( 1.0 - smooth, 0.08 );
		o.Metalness = metal;
	}
}
