import sbox.surface.v1;

// SCP: Secret Laboratory's falling water (Shader Graphs/WVFX_WaterShader fixed). It isn't lit: it shows what's behind it,
// tinted and pushed about the screen by two layers of scrolling noise, with a little of a dark-blue-to-grey ramp of the
// noise overlaid, and replaces what it covers. The incinerator's heat haze (Shader Graphs/VFX_HeatWave_Fresnel) is the same
// graph, but shows only towards its edges, by a fresnel.

[ShaderFlag( "translucent" ), ShaderFlagOf( "bWantsFBCopyTexture", "Translucent" )]
public struct ScpSlWater : ISurface
{
	[Engine( EngineResource.FrameBufferCopy )] Texture2D WaterFrameBufferCopy;
	[Sampler( Filter.Trilinear, Address.Mirror )] SamplerState WaterTrilinearMirror;

	// Always on: the mount draws translucent materials apart from the batches, by this feature.
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Noise;  // _Base_text
	[Srgb] Texture2D Distortion;                                         // _Distortion_text
	float4 TintColor = 1;                                                // _Color
	float4 Tiling = 1;                                                   // _Base_text_tiling, then _Distortion_text_tiling
	float2 ScrollSpeed;                                                  // _Scroll_Speed, in uv a second
	float2 SecondaryScrollSpeed;                                         // _Secondary_Scroll_Speed
	float Intensity;                                                     // _Intensity: how far the noise moves what's behind, in screen uv
	bool Fresnel;                                                        // seen only as much as it's side on

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float first = i.Sample( Noise, i.Uv * Tiling.xy + i.Time * ScrollSpeed ).r;
		// The second layer turns about the middle of its uv, by the graph's fixed angle.
		float2 d = i.Uv * Tiling.zw + i.Time * SecondaryScrollSpeed - 0.5;
		float2 turned = float2( dot( d, float2( -0.654988, 0.755639 ) ), dot( d, float2( -0.755639, -0.654988 ) ) ) + 0.5;
		float noise = lerp( first, i.Sample( Distortion, turned ).r, 0.3 );

		float3 behind = WaterFrameBufferCopy.SampleLevel( WaterTrilinearMirror, ( i.ScreenUv + noise * Intensity ) * ( any( i.FrameBufferUvScale ) ? i.FrameBufferUvScale : 1 ), 0 ).rgb;
		float3 tinted = behind * TintColor.rgb;
		float3 ramp = lerp( float3( 0.0102795, 0.0233990, 0.0660377 ), 0.622642, saturate( ( noise - 0.226047 ) * 3.803761 ) );
		float3 overlay = select( tinted <= 0.5, 2 * tinted * ramp, 1 - 2 * ( 1 - tinted ) * ( 1 - ramp ) );

		o.Albedo = 0;
		o.Emission = lerp( tinted, overlay, 0.1 );
		o.Unlit = true;
		o.Opacity = Fresnel ? pow( 1 - saturate( dot( normalize( i.Normal ), normalize( i.View ) ) ), 5.07 ) : 1;
		o.ScreenReflections = false;
	}

	// It replaces what's behind it, which it has drawn itself, except where a haze fades.
	public float4 Composite( float4 shaded, SurfaceOutput m, SurfaceInput i )
	{
		shaded.a = Fresnel ? m.Opacity : 1.0;
		return shaded;
	}
}
