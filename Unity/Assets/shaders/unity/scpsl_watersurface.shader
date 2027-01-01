import sbox.surface.v1;

// SCP: Secret Laboratory's standing water (Shader Graphs/VFX_WaterSurface): the floor of the flooded rooms. Like the
// falling water it isn't lit: it shows what's under it, tinted, pushed about the screen by two scrolling noise textures
// and stretched a little by a third layer of gradient noise, and replaces what it covers.

[ShaderFlag( "translucent" ), ShaderFlagOf( "bWantsFBCopyTexture", "Translucent" )]
public struct ScpSlWaterSurface : ISurface
{
	[Engine( EngineResource.FrameBufferCopy )] Texture2D WaterFrameBufferCopy;
	[Sampler( Filter.Trilinear, Address.Mirror )] SamplerState WaterTrilinearMirror;

	// Always on: the mount draws translucent materials apart from the batches, by this feature.
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Noise;  // the graph's first texture
	[Srgb] Texture2D Distortion;                                         // its second
	float4 TintColor = 1;                                                // _Color
	float2 ScrollSpeed;                                                  // _Speed, in uv a second
	float2 SecondaryScrollSpeed;                                         // _Speed_2
	float2 StretchSpeed;                                                 // _Distort_Speed
	float Intensity;                                                     // _Intensity: how far the noise moves what's under, in screen uv
	float StretchIntensity;                                              // _Distort_Intensity

	// The graph's gradient noise, as Shader Graph's node makes it.
	static float2 GradientDirection( float2 p )
	{
		p = p % 289;
		float x = ( 34 * p.x + 1 ) * p.x % 289 + p.y;
		x = ( 34 * x + 1 ) * x % 289;
		x = frac( x / 41 ) * 2 - 1;
		return normalize( float2( x - floor( x + 0.5 ), abs( x ) - 0.5 ) );
	}

	static float GradientNoise( float2 p )
	{
		float2 ip = floor( p ), fp = frac( p );
		float d00 = dot( GradientDirection( ip ), fp );
		float d01 = dot( GradientDirection( ip + float2( 0, 1 ) ), fp - float2( 0, 1 ) );
		float d10 = dot( GradientDirection( ip + float2( 1, 0 ) ), fp - float2( 1, 0 ) );
		float d11 = dot( GradientDirection( ip + 1 ), fp - 1 );
		fp = fp * fp * fp * ( fp * ( fp * 6 - 15 ) + 10 );
		return lerp( lerp( d00, d01, fp.y ), lerp( d10, d11, fp.y ), fp.x ) + 0.5;
	}

	// The graph turns its second and third layers about the middle of their uv, by a fixed angle.
	static float2 Turn( float2 uv )
	{
		float2 d = uv - 0.5;
		return float2( dot( d, float2( -0.654988, 0.755639 ) ), dot( d, float2( -0.755639, -0.654988 ) ) ) + 0.5;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float noise = i.Sample( Noise, i.Uv * 4 + i.Time * ScrollSpeed ).r
			+ i.Sample( Distortion, Turn( i.Uv * 5 + i.Time * SecondaryScrollSpeed ) ).r;
		float stretch = GradientNoise( Turn( i.Uv * 6 + i.Time * StretchSpeed ) * 3 );
		float2 uv = ( i.ScreenUv + noise * Intensity ) * ( 1 + StretchIntensity * ( 1 - stretch ) );

		float3 under = WaterFrameBufferCopy.SampleLevel( WaterTrilinearMirror, uv * ( any( i.FrameBufferUvScale ) ? i.FrameBufferUvScale : 1 ), 0 ).rgb;

		o.Albedo = 0;
		o.Emission = under * TintColor.rgb;
		o.Unlit = true;
		o.Opacity = 1;
		o.ScreenReflections = false;
	}

	// It replaces what's under it, which it has drawn itself.
	public float4 Composite( float4 shaded, SurfaceOutput m, SurfaceInput i )
	{
		shaded.a = 1.0;
		return shaded;
	}
}
