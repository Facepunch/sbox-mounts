#include "sbox/pass.slangh"
#include "sbox/post/shared.slangh"
#include "sbox/shared.slangh"

Mode( Default );
Mode( Forward );

RenderState( DepthEnable, false );
RenderState( DepthWriteEnable, false );
RenderState( BlendEnable, true );
RenderState( SrcBlend, ONE );
RenderState( DstBlend, ONE );

bool MixedResolution < Attribute( "MixedResolution" ); >;
float HaloMip < Attribute( "HaloMip" ); >;
Texture2D ParticleBloom < Attribute( "ParticleBloom" ); SrgbRead( false ); >;

struct VertexInput
{
	float3 position : POSITION < Semantic( PosXyz ); >;
	float2 uv : TEXCOORD0 < Semantic( LowPrecisionUv ); >;
};

struct PixelInput
{
	float4 position : SV_Position;
	float2 uv : TEXCOORD0;
};

[shader( "vertex" )]
PixelInput MainVs( VertexInput i )
{
	PixelInput o;
	o.position = float4( i.position.xy, 0, 1 );
	o.uv = i.uv;
	return o;
}

// Use the same full-resolution depth samples as the half-resolution sprite pass.
// Renormalize the bilinear weights at silhouettes so fire stays behind foreground geometry.
float3 Upsample( PixelInput i )
{
	// Most of the view is empty. Skip depth and colour gathers outside the cards.
	if ( !any( ParticleBloom.SampleLevel( g_sTrilinearClamp, i.uv, 0 ).rgb ) ) return 0;

	int2 size = int2( g_vViewportSize.xy * 0.5 );
	float2 pos = i.uv * size - 0.5;
	float2 f = frac( pos );
	float depth = Depth::GetNormalized( i.position.xy );
	float4 sum = 0;
	[unroll] for ( int k = 0; k < 4; k++ )
	{
		int2 offset = int2( k & 1, k >> 1 );
		int2 p = clamp( int2( floor( pos ) ) + offset, 0, size - 1 );
		float sampleDepth = Depth::GetNormalized( p * 2 + 1 + g_vViewportOffset );
		float2 w = lerp( 1 - f, f, float2( offset ) );
		float weight = w.x * w.y * saturate( 1 - abs( sampleDepth - depth ) / max( depth * 0.02, 1e-6 ) );
		sum += float4( ParticleBloom.Load( int3( p, 0 ) ).rgb, 1 ) * weight;
	}
	return sum.rgb / max( sum.a, 1e-6 );
}

[shader( "pixel" )]
float4 MainPs( PixelInput i ) : SV_Target0
{
	if ( MixedResolution ) return float4( Upsample( i ), 0 );

	float3 core = ParticleBloom.SampleLevel( g_sTrilinearClamp, i.uv, HaloMip - 2 ).rgb;
	float3 halo = ParticleBloom.SampleLevel( g_sTrilinearClamp, i.uv, HaloMip ).rgb;
	// Combined intensity calibrated against paired effects-bloom captures.
	return float4( (core + halo) * 1.5, 0 );
}
