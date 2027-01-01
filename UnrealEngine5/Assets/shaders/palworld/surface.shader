import sbox.surface.v1;

public struct PalworldSurface : ISurface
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
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;

	float2 Scroll;
	Texture2D ColorMask;
	float3 MaskTint;
	float MaskSaturation;
	float2 HueShift;
	[Srgb] Texture2D Matcap;
	bool HasMatcap;
	bool HasColorMask;
	[Srgb] Texture2D Iris;
	[Srgb] Texture2D Pupil;
	[Srgb] Texture2D Highlight;
	float3 EyeDepth;
	bool HasEyes;

	Texture2D NormalMask;
	Texture2D NormalOverlay;
	Texture2D NormalMask2;
	Texture2D NormalOverlay2;
	float2 OverlayStrength;
	bool HasJewel;
	Texture2D JewelMask;
	float2 Jewel;
	float3 RimColor;
	float2 Rim;
	float HalfLambert;
	float ToonyFactor;
	float2 EmissionScroll;
	Texture2D TransparencyMask;
	float Transparency;
	[Srgb] Texture2D Overlay;
	bool HasOverlay;
	float3 EmissionColor;

	#include "lit.slangh"

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * UVScale + UVOffset + Scroll * i.Time;
		float2 dx = i.UvDdx * UVScale, dy = i.UvDdy * UVScale;
		float4 color = UseLinearColor ? i.SampleGrad( LinearColor, uv, dx, dy )
			: i.SampleGrad( Color, uv, dx, dy );
		if ( HasEyes )
		{
			float2 gaze = float2( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ) );
			float4 iris = i.Sample( Iris, uv + gaze * EyeDepth.x );
			float4 pupil = i.Sample( Pupil, uv + gaze * EyeDepth.y );
			float4 highlight = i.Sample( Highlight, uv + gaze * EyeDepth.z );
			float3 eye = lerp( iris.rgb, pupil.rgb, pupil.a );
			color.rgb = lerp( color.rgb, eye, iris.a * i.Sample( ColorMask, uv ).r );
			color.rgb += highlight.rgb * highlight.a;
		}
		else if ( HasColorMask )
		{
			float mask = i.SampleGrad( ColorMask, uv, dx, dy ).r;
			float grey = dot( color.rgb, float3( 0.2126, 0.7152, 0.0722 ) );
			float3 tinted = lerp( grey.xxx, color.rgb, MaskSaturation );
			if ( any( HueShift != 0 ) )
			{
				float angle = HueShift.x * 6.2831853 + i.Time * HueShift.y;
				float3 axis = float3( 0.57735027 );
				float3 center = dot( axis, tinted ) * axis;
				tinted = center + (tinted - center) * cos( angle ) + cross( axis, tinted ) * sin( angle );
			}
			color.rgb = lerp( color.rgb, tinted * MaskTint, mask );
		}
		if ( HasOverlay )
		{
			float4 overlay = i.SampleGrad( Overlay, uv, dx, dy );
			color.rgb = lerp( color.rgb, overlay.rgb, overlay.a );
		}
		if ( AlphaTest && Transparency > 0 )
			color.a *= 1 - i.SampleGrad( TransparencyMask, uv, dx, dy ).r * Transparency;
		ReadSurface( i, uv, color, o, EmissionScroll * i.Time );
		if ( !AlphaTest && !Translucent && !Additive ) o.Opacity = i.VertexTint.a;
		o.Additive = Additive;

		if ( OverlayStrength.x != 0 )
		{
			float3 n = ReadNormal( i.SampleGrad( NormalOverlay, uv, dx, dy ).rg, OverlayStrength.x );
			o.Normal = normalize( lerp( o.Normal, i.ToWorld( n ), i.SampleGrad( NormalMask, uv, dx, dy ).r ) );
		}
		if ( OverlayStrength.y != 0 )
		{
			float3 n = ReadNormal( i.SampleGrad( NormalOverlay2, uv, dx, dy ).rg, OverlayStrength.y );
			o.Normal = normalize( lerp( o.Normal, i.ToWorld( n ), i.SampleGrad( NormalMask2, uv, dx, dy ).r ) );
		}
		if ( HasJewel )
		{
			float mask = i.SampleGrad( JewelMask, uv, dx, dy ).r;
			o.Metalness = lerp( o.Metalness, Jewel.x, mask );
			o.Roughness = lerp( o.Roughness, Jewel.y, mask );
		}
		if ( HasMatcap )
		{
			float3 right = normalize( cross( float3( 0, 0, 1 ), i.View ) + float3( 0, 0.00001, 0 ) );
			float2 sphere = float2( dot( right, o.Normal ), dot( cross( i.View, right ), o.Normal ) );
			o.Albedo = 0;
			o.Emission = i.Sample( Matcap, 0.5 + sphere * float2( 0.5, -0.5 ) ).rgb;
		}
		if ( EmissionStrength != 0 )
			o.Emission *= EmissionColor;
		if ( Rim.x > 0 )
		{
			float edge = pow( 1 - saturate( dot( i.View, o.Normal ) ), Rim.x );
			o.Emission += RimColor * lerp( Rim.y, 1, edge );
		}
	}

	// Add the diffuse wrap to the stock PBR response, keeping visibility and attenuation.
	public float3 Light( SurfaceOutput o, SurfaceInput i, LightSample light )
	{
		if ( HalfLambert == 0 && ToonyFactor == 0 ) return 0;
		float ndl = dot( o.Normal, light.Direction );
		float diffuse = saturate( (ndl + HalfLambert) / (1 + HalfLambert) );
		float toon = smoothstep( 0, 0.1, diffuse );
		float wrap = lerp( diffuse, toon, ToonyFactor ) - saturate( ndl );
		return o.Albedo * (1 - o.Metalness) * light.Color * (wrap * light.Attenuation * light.Visibility / 3.14159265);
	}
}
