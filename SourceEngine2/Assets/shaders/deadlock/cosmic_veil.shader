import sbox.surface.v1;

// Derived from Source 2 Viewer's Citadel shaders, MIT licensed.
[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), Translucent, Blend( BlendMode.Alpha ), TwoSided,
	ShaderFlag( "translucent" ), ShaderFlag( "bWantsFBCopyTexture" ), ShaderFlag( "renderbackfaces" ), ShaderFlag( "DoNotCastShadows" )]
public struct CosmicVeil : ISurface
{
	Texture2D Masks;
	Texture2D WarpMask;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ScreenSampler;
	bool DoubleSidedVeil;
	float2 HueShiftAmounts = float2( -0.1, 0.1 );
	float2 RefractBlurAmounts = 0.005;
	float2 RefractBrightnessAmounts = float2( 1, 0.2 );
	float2 RefractNoiseAmounts = 0.5;
	float2 RefractBlurAmountsVeiled = 0.005;
	float2 RefractBrightnessAmountsVeiled = float2( 1, 0.2 );
	float2 RefractNoiseAmountsVeiled = 0.5;
	float RevealMax = 1;
	float2 WarpMaskBrightnessAmounts = 1;
	float SmokeRateVariance = -0.8;
	float SmokeSpeed = 1;
	float SmokeStepRotation = 0.01;
	float SmokeStepSize = 0.005;
	float2 SmokeSpatialFrequencies = float2( 12, 17 );

	float2 WarpUv( float2 uv, float amount, float time )
	{
		float2 rate = float2( 0.5 - 0.5 * SmokeRateVariance, 0.5 + 0.5 * SmokeRateVariance ) * SmokeSpeed * time;
		float sine, cosine;
		sincos( SmokeStepRotation, sine, cosine );
		float2 p = uv * 2 - 1;
		for ( int step = 0; step < 25; step++ )
		{
			p += SmokeStepSize * float2( sin( SmokeSpatialFrequencies.y * p.y + rate.y ), cos( SmokeSpatialFrequencies.x * p.x + rate.x ) );
			p = float2( cosine * p.x - sine * p.y, sine * p.x + cosine * p.y );
		}
		return lerp( uv, p * 0.5 + 0.5, amount );
	}

	// Rotates the hue and keeps the brightest channel.
	static float3 ShiftHue( float3 color, float shift )
	{
		float peak = max( color.r, max( color.g, color.b ) );
		float chroma = peak - min( color.r, min( color.g, color.b ) );
		if ( chroma <= 0 ) return color;
		float hue = peak == color.r ? ( color.g - color.b ) / chroma : peak == color.g ? 2 + ( color.b - color.r ) / chroma : 4 + ( color.r - color.g ) / chroma;
		float3 ramp = saturate( abs( frac( hue / 6 + shift + float3( 1, 2.0 / 3, 1.0 / 3 ) ) * 6 - 3 ) - 1 );
		return peak - chroma + chroma * ramp;
	}

	float3 BlurScene( SurfaceInput i, float2 center, float radius )
	{
		static const float2 offsets[8] = {
			float2( -0.0876, 0.9703 ), float2( 0.4802, 0.5651 ), float2( 0.1851, 0.1580 ), float2( -0.2616, -0.0617 ),
			float2( -0.5477, -0.6603 ), float2( -0.5325, 0.0711 ), float2( -0.0751, -0.8954 ), float2( 0.6384, -0.4054 )
		};
		float3 sum = Background.SampleLevel( ScreenSampler, saturate( center ) * i.FrameBufferUvScale, 0 ).rgb;
		for ( int tap = 0; tap < 8; tap++ )
			sum += Background.SampleLevel( ScreenSampler, saturate( center + offsets[tap] * radius ) * i.FrameBufferUvScale, 0 ).rgb;
		return sum / 9;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = saturate( i.Uv );
		float2 warp = i.Sample( WarpMask, uv ).rg;
		float2 warped = warp.x > 0 ? saturate( WarpUv( uv, warp.x, i.Time ) ) : uv;
		float2 masks = i.SampleGrad( Masks, warped, i.UvDdx, i.UvDdy ).rg;

		// The front shows the scene in gray. The back shows it in color with a shifted hue.
		bool veiled = i.FrontFace || DoubleSidedVeil;
		float2 noiseRange = veiled ? RefractNoiseAmountsVeiled : RefractNoiseAmounts;
		float2 blurRange = veiled ? RefractBlurAmountsVeiled : RefractBlurAmounts;
		float2 brightnessRange = veiled ? RefractBrightnessAmountsVeiled : RefractBrightnessAmounts;
		float blur = lerp( blurRange.x, blurRange.y, masks.x );
		float2 noise = frac( 52.9829189 * frac( dot( i.ScreenPosition.xy, float2( 0.06711056, 0.00583715 ) ) + float2( 0, 0.37 ) ) ) * 2 - 1;
		float3 color = BlurScene( i, i.ScreenUv + noise * blur * lerp( noiseRange.x, noiseRange.y, masks.x ), blur );
		if ( veiled )
			color = dot( color, float3( 0.2125, 0.7154, 0.0721 ) );
		else
			color = lerp( color, ShiftHue( color, lerp( HueShiftAmounts.x, HueShiftAmounts.y, masks.y ) ), lerp( 0.7, 1, masks.x ) );

		color *= lerp( brightnessRange.x, brightnessRange.y, masks.x );
		o.Albedo = color * lerp( WarpMaskBrightnessAmounts.x, WarpMaskBrightnessAmounts.y, warp.x );
		o.Opacity = i.VertexTint.a * RevealMax < warp.y ? 0 : 1;
		o.Unlit = true;
	}
}
