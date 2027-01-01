import sbox.surface.v1;

// Only transparent refractors request a copy of the opaque scene.
[Translucent, Blend( BlendMode.Alpha ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct PalworldGlass : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D LinearColor;
	bool UseLinearColor;
	Texture2D Normal;
	Texture2D Masks;
	[Srgb] Texture2D SrgbMasks;
	bool UseSrgbMasks;
	[Srgb] Texture2D Emission;
	[Srgb] Texture2D Subsurface;
	float4 Tint = 1;
	float2 UVScale = 1;
	float2 UVOffset;
	float AlphaTestReference;
	float NormalStrength;
	float EmissionStrength;
	float Roughness;
	float Metalness;
	float SpecularScale;
	float2 RoughnessAdjust;
	float2 MetalnessAdjust;
	float OcclusionAdd;
	int MaskLayout;
	float Contrast;
	float Saturation;
	float3 TransmissionColor;
	bool HasSubsurface;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ScreenSampler;
	float IOR;
	float FresnelPower;
	float RefractionTint;
	float3 RimColor;
	float2 WaveSpeed;
	float4 Foam;
	float FoamDistance;
	bool Water;
	float3 Absorption;
	float3 Scattering;
	float BackgroundScale = 1;
	bool HasJewel;
	Texture2D JewelMask;
	float2 Jewel;

	#include "lit.slangh"

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * UVScale + UVOffset;
		if ( Water ) uv.y += WaveSpeed.x * i.Time;
		float4 color = UseLinearColor ? i.SampleGrad( LinearColor, uv, i.UvDdx * UVScale, i.UvDdy * UVScale )
			: i.SampleGrad( Color, uv, i.UvDdx * UVScale, i.UvDdy * UVScale );
		ReadSurface( i, uv, color, o );
		if ( HasJewel )
		{
			float mask = i.SampleGrad( JewelMask, uv, i.UvDdx * UVScale, i.UvDdy * UVScale ).r;
			o.Metalness = lerp( o.Metalness, Jewel.x, mask );
			o.Roughness = lerp( o.Roughness, Jewel.y, mask );
		}
		if ( Water && NormalStrength != 0 )
		{
			float2 wave = i.Uv.yx * UVScale + WaveSpeed.y * i.Time;
			float3 n = ReadNormal( i.SampleGrad( Normal, wave, i.UvDdx.yx * UVScale, i.UvDdy.yx * UVScale ).rg, NormalStrength );
			o.Normal = normalize( o.Normal + i.TangentV * n.x + i.TangentU * n.y );
		}
		// Project the camera-relative refracted point the same way as the stock glass surface.
		float3 ray = i.Orthographic ? i.CameraDirection : normalize( i.PositionFromOrigin );
		float edge = pow( 1 - saturate( dot( -ray, o.Normal ) ), FresnelPower );
		// A missing opaque hit (sky or a depth-less preview) cannot define a refracted point.
		float farDepth = dot( i.ScenePosition - i.Camera, i.CameraDirection );
		float depth = farDepth < i.FarPlane ? max( 0, dot( i.ScenePosition - i.Position, ray ) ) : 0;
		float opacity = saturate( o.Opacity + edge );
		o.ScreenReflections = false;
		o.Emission += RimColor * edge;
		if ( Water && Tint.a <= 0 ) o.Albedo = 0;

		// Without a refracted ray, let the blend unit transmit the destination directly.
		// The masked frame-buffer copy only contains pixels with opaque depth.
		if ( depth == 0 && RefractionTint == 0 )
		{
			o.Opacity = (1 - (1 - opacity) * BackgroundScale) * i.VertexTint.a;
			return;
		}
		float2 screen = i.ScreenUv;
		if ( depth > 0 && !i.Orthographic && !i.Skybox )
		{
			float3 refracted = i.PositionFromOrigin + refract( ray, o.Normal, rcp( IOR ) ) * depth;
			float4 clip = mul( i.WorldToProjection, float4( refracted, 0 ) );
			if ( all( abs( clip.xy ) < clip.w ) ) screen = clip.xy / clip.w * float2( 0.5, -0.5 ) + 0.5;
		}
		float3 behind = Background.SampleLevel( ScreenSampler, screen * i.FrameBufferUvScale, 0 ).rgb;
		if ( Water )
		{
			float3 transmission = exp( -depth * (Absorption + Scattering) );
			float3 scatter = Scattering / max( Absorption + Scattering, 1e-8 );
			behind = behind * transmission * BackgroundScale + scatter * (1 - transmission);
		}
		o.Emission += behind * lerp( 1, o.Albedo, RefractionTint ) * (1 - opacity);
		o.Albedo *= opacity;
		if ( Water && depth > 0 && FoamDistance > 0 )
			o.Emission += Foam.rgb * Foam.a * saturate( 1 - depth / FoamDistance );
		o.Opacity = i.VertexTint.a;
	}
}
