import sbox.surface.v1;

#include "lightmap.slangh"
#include "environment_layers.slangh"

// Derived from Source 2 Viewer's Citadel shaders, MIT licensed.
[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" )]
public struct Pbr : ISurface
{
	typealias Varyings = WorldVaryings;

	[Srgb, Opacity] Texture2D Color;
	Texture2D NormalRoughness;
	Texture2D Metalness;
	Texture2D SelfIllumMask;
	Texture2D TintMask;
	Texture2D TintMaskRimLightMask;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool UseNprLighting;
	[Feature] bool PaintVertexColors;
	[Feature] bool VertexColor;
	[Feature] bool Glass;
	[ParameterKey( "Glass" )] Texture2D GlassMask;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ScreenSampler;
	[Feature] bool SelfIllum;
	[Feature] bool Unlit;
	bool MaskColorTint1 = true;
	bool MaskVertexColorTint1 = true;
	bool UseSecondaryUvForSelfIllum1;
	bool ApplyTintToVertexColors1;
	[ParameterKey( "g_fVertexColorStrength1" )] float VertexColorStrength1 = 1;
	[Color] float3 ColorTint1 = 1;
	int TextureColorTintMode1;
	float3 AlbedoContrastSaturationBrightness1 = 1;
	float3 AverageColor;
	[Color] float3 SelfIllumTint1 = 1;
	float SelfIllumScale1;
	float SelfIllumAlbedoFactor1 = 1;
	[Color] float3 SelfIllumFresnelMaskTint1 = 1;
	float SelfIllumFresnelMaskExponent1 = 5;
	float2 SelfIllumFresnelMaskRange1 = float2( 0, 1 );
	float2 AlbedoScrollSpeed1;
	float2 NormalAndRoughnessScrollSpeed1;
	float2 SelfIllumScrollSpeed1;
	float AlphaTestReference1 = 0.5;
	float AlphaAnglePower1;
	float AlphaBoostStrength1 = 3;
	float AlphaBoostDistance1 = 20000;
	float OpacityScale1 = 1;
	float UnlitAdditiveScale1 = 1;

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.Paint = ( PaintVertexColors || VertexColor ) && values.HasPaint > 0 ? float4( SrgbGammaToLinear( values.Paint.rgb ), values.Paint.a ) : 1;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float4 color = ShadeWorld( i, lighting, o );
		if ( Glass )
		{
			// The scene behind shows through the albedo, which thickens at grazing angles.
			float mask = i.Sample( GlassMask, i.Uv ).r * ( 1 - o.Metalness ) * 0.96;
			float3 transmission = min( 1, pow( max( o.Albedo, 0.01 ), 1 / max( dot( i.View, o.Normal ), 0.01 ) ) );
			color.rgb += Background.SampleLevel( ScreenSampler, i.ScreenUv * i.FrameBufferUvScale, 0 ).rgb * transmission * mask;
		}
		return color;
	}

	float3 TintedAlbedo( float3 color, float3 vertexTint, float tintMask )
	{
		float3 vertex = lerp( 1.0, vertexTint, ( MaskVertexColorTint1 ? tintMask : 1.0 ) * VertexColorStrength1 );
		if ( ApplyTintToVertexColors1 ) color *= vertex;
		float3 albedo = CorrectColor( color, AlbedoContrastSaturationBrightness1, AverageColor );
		albedo = lerp( albedo, TintColor( albedo, ColorTint1, TextureColorTintMode1 ), MaskColorTint1 ? tintMask : 1.0 );
		return ApplyTintToVertexColors1 ? albedo : albedo * vertex;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv + frac( AlbedoScrollSpeed1 * i.Time );
		float4 color = i.Sample( Color, uv );
		float3 normalRoughness = i.Sample( NormalRoughness, i.Uv + frac( NormalAndRoughnessScrollSpeed1 * i.Time ) ).rgb;
		float tintMask = UseNprLighting ? i.Sample( TintMaskRimLightMask, uv ).r : i.Sample( TintMask, uv ).r;
		o.Albedo = TintedAlbedo( color.rgb, i.VertexTint.rgb * i.Varyings.Paint.rgb, tintMask );
		o.Normal = i.NormalFromHemiOctahedron( normalRoughness.rg );
		o.Roughness = normalRoughness.b;
		bool usesOpacity = AlphaTest || Translucent || AdditiveBlend;
		o.Metalness = usesOpacity ? i.Sample( Metalness, uv ).r : color.a;
		o.Opacity = 1;
		if ( usesOpacity )
		{
			o.Opacity = color.a * i.VertexTint.a * i.Varyings.Paint.a;
			if ( AlphaAnglePower1 != 0 )
			{
				float facing = abs( dot( i.CameraDirection, o.Normal ) );
				o.Opacity *= pow( max( AlphaAnglePower1 < 0 ? 1 - facing : facing, 0.001 ), abs( AlphaAnglePower1 ) );
			}
			o.Opacity *= AlphaTest ? lerp( 1, AlphaBoostStrength1, saturate( i.ViewDistance / max( AlphaBoostDistance1, 1 ) ) ) : OpacityScale1;
		}
		o.AlphaTestReference = AlphaTestReference1;
		o.Additive = AdditiveBlend;
		o.Unlit = Unlit;
		if ( SelfIllum )
		{
			float2 emissiveUv = ( UseSecondaryUvForSelfIllum1 ? i.Uv2 : i.Uv ) + frac( SelfIllumScrollSpeed1 * i.Time );
			float mask = i.Sample( SelfIllumMask, emissiveUv ).r;
			float3 glow = SrgbGammaToLinear( SelfIllumTint1 ) * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor1 );

			// Grazing angles take the fresnel tint.
			float fresnel = pow( max( dot( i.View, o.Normal ), 0 ), SelfIllumFresnelMaskExponent1 );
			float range = SelfIllumFresnelMaskRange1.y - SelfIllumFresnelMaskRange1.x;
			float facing = range != 0 ? saturate( ( fresnel - SelfIllumFresnelMaskRange1.x ) / range ) : step( SelfIllumFresnelMaskRange1.x, fresnel );
			float3 fresnelTint = lerp( SrgbGammaToLinear( SelfIllumFresnelMaskTint1 ), 1.0, facing );

			// The glow replaces the albedo, so bright parts aren't lit twice.
			o.Albedo = lerp( o.Albedo * lerp( 1.0, fresnelTint, mask ), glow * fresnelTint, mask * saturate( SelfIllumScale1 ) );
			if ( !Unlit ) o.Emission = o.Albedo * ( mask * SelfIllumScale1 );
		}
		if ( Unlit && AdditiveBlend ) o.Albedo *= UnlitAdditiveScale1;
		if ( Glass ) o.AmbientOcclusion = 1;
	}
}
