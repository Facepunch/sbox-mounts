#ifndef CREATION_ANIMATION_HLSL
#define CREATION_ANIMATION_HLSL

StaticCombo( S_ANIMATED, F_ANIMATED, Sys( ALL ) );

// What animations change, as in NifChannel.
static const int ChannelOffsetU = 0;
static const int ChannelOffsetV = 1;
static const int ChannelScaleU = 2;
static const int ChannelScaleV = 3;
static const int ChannelAlpha = 4;
static const int ChannelAlphaThreshold = 5;
static const int ChannelEmissiveColor = 6;
static const int ChannelEmissiveMultiple = 7;
static const int ChannelFalloffStart = 8;
static const int ChannelFalloffStop = 9;
static const int ChannelFalloffStartOpacity = 10;
static const int ChannelFalloffStopOpacity = 11;
static const int ChannelGlossiness = 12;
static const int ChannelSpecularStrength = 13;
static const int ChannelSpecularColor = 14;
static const int ChannelEnvironmentScale = 15;
static const int ChannelRefractionStrength = 16;

#if S_ANIMATED
	// How each channel plays, in the first row: cycles a second, phase, sample count, and the row of its samples,
	// which is negative if they're also played backwards.
	CreateInputTexture2D( CurveMap, Linear, 32, "None", "", "Animation,20/10", Default4( 0, 0, 0, 0 ) );
	Texture2D g_tCurves < Channel( RGBA, Box( CurveMap ), Linear ); OutputFormat( RGBA32323232F ); SrgbRead( false ); >;
	// Offset, then scale.
	float4 g_vUvTransform < Default4( 0, 0, 1, 1 ); >;
#endif

// What a channel is at the moment, or else the value that it always has.
float3 Animate( int channel, float3 value )
{
	#if S_ANIMATED
		float4 playback = g_tCurves.Load( int3( channel, 0, 0 ) );
		int count = (int)playback.z;
		if ( count > 0 )
		{
			int row = (int)abs( playback.w );
			float cycle = g_flTime * playback.x + playback.y;
			float amount = playback.w < 0 ? 1 - abs( 1 - 2 * frac( cycle * 0.5 ) ) : frac( cycle );
			float position = amount * (count - 1);
			int index = min( (int)position, count - 1 );
			float3 from = g_tCurves.Load( int3( index, row, 0 ) ).rgb;
			float3 to = g_tCurves.Load( int3( min( index + 1, count - 1 ), row, 0 ) ).rgb;
			return lerp( from, to, position - index );
		}
	#endif
	return value;
}

float Animate( int channel, float value )
{
	return Animate( channel, value.xxx ).x;
}

float2 AnimateTexCoord( float2 uv )
{
	#if S_ANIMATED
		float2 offset = float2( Animate( ChannelOffsetU, g_vUvTransform.x ), Animate( ChannelOffsetV, g_vUvTransform.y ) );
		float2 scale = float2( Animate( ChannelScaleU, g_vUvTransform.z ), Animate( ChannelScaleV, g_vUvTransform.w ) );
		return uv * scale + offset;
	#else
		return uv;
	#endif
}

// Moves opacity along with the threshold that it's tested against, which stays where it is.
float AnimateAlphaTest( float opacity )
{
	#if S_ANIMATED && S_ALPHA_TEST
		return opacity + g_flAlphaTestReference - Animate( ChannelAlphaThreshold, g_flAlphaTestReference );
	#else
		return opacity;
	#endif
}

#endif
