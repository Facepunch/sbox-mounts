import sbox.surface.v1;
#ifndef SURFACE_GPU_DRIVEN
#include "anisotropic_gloss.slangh"
#endif
#include "color_adjustment.slangh"
#include "surface_layers.slangh"

public struct CharacterVaryings
{
	public float2 Primary;
	public float2 Detail;
	public float3 GlossDirection;
}

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Character : ISurface
{
	typealias Varyings = CharacterVaryings;

	[Srgb( false )] Texture2D AnisoGloss;
	[Feature] bool AnisotropicGloss;
	[Feature] bool SphericalProjectedAnisotropicTangents;
	float3 SphericalAnisotropyPole = float3( 0, 0, 1 );
	[ParameterKey( "g_vSphericalAnisotropyAngle" )] float SphericalAnisotropyAngle;
	[Srgb, Opacity] Texture2D Color;
	[Srgb( false )] Texture2D Normal;
	[ParameterKey( "Metalness" ), Srgb( false )] Texture2D MetalnessSheen;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[ParameterKey( "IridescentThickness_Mask" ), Srgb( false )] Texture2D IridescentThicknessMask;
	[Srgb] Texture2D Detail;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature] bool ClothShading;
	[Feature] bool Iridescence;
	[Feature] bool EnableAdjustments;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool DoNotCastShadows;

	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float TexCoordRotation;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float3 SheenTintColor = 1;
	float SheenScale = 0.667;
	float IridescentStrength = 0.75;
	float IridescentHueShift = 0.5;
	float IridescentFresnelStrength = 2;
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;
	float Brightness = 1;
	float Contrast = 1;
	float HueShift;
	float Saturation = 1;
	float TextureRoughnessBrightness = 1;
	float TextureRoughnessContrast = 1;
	bool MaskRoughnessAdjustmentsByTintMask;
	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailBlendFactor = 1;
	int DetailBlendMode;
	int MaskDetailTextureByTintMask;
	float DetailBrightness = 1;
	float DetailContrast = 1;
	float DetailHueShift;
	float DetailSaturation = 1;
	bool FogEnabled = true;

	float3 AdjustColor( float3 color, float contrast, float brightness, float hue, float saturation )
	{
		color = saturate( lerp( 0.5, color, contrast ) * brightness );
		return saturate( AdjustHueSaturation( color, hue, saturation ) );
	}

	public void Vertex( inout WorldVertexInput v, inout CharacterVaryings uv )
	{
		#ifndef SURFACE_GPU_DRIVEN
		if ( AnisotropicGloss && SphericalProjectedAnisotropicTangents )
			uv.GlossDirection = ProjectGlossDirection( v, SphericalAnisotropyPole, SphericalAnisotropyAngle );
		#endif
		uv.Primary = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation ) + TexCoordCenter + TexCoordOffset + v.Time * TexCoordScrollSpeed;
		if ( EnableAdjustments )
			uv.Detail = DetailTextureUv( uv.Primary, DetailTexCoordScale, DetailTexCoordRotation, DetailTexCoordOffset );
	}

	float3 ReadMaterial( SurfaceInput<Varyings> i, inout SurfaceOutput o, out float2 roughness )
	{
		float2 uv = i.Varyings.Primary;
		i.UvDdx = i.VaryingsDdx.Primary;
		i.UvDdy = i.VaryingsDdy.Primary;
		float4 color = i.Sample( Color, uv );
		float4 normal = i.Sample( Normal, uv );
		float2 finish = i.Sample( MetalnessSheen, uv ).gb;
		float mask = UseTintMask ? i.Sample( TintMask, uv ).r : 1;
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Albedo = color.rgb * lerp( 1, tint, UseTintMask ? mask : 1 );
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace ) o.Normal = reflect( o.Normal, i.Normal );
		roughness = AnisotropicGloss ? i.Sample( AnisoGloss, uv ).rg : normal.bb;
		o.Metalness = finish.x;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent ? color.a * OpacityScale : 1);
		o.AlphaTestReference = AlphaTestReference;
		o.OpacityUvScale = TexCoordScale;
		if ( EnableAdjustments )
		{
			float weight = MaskRoughnessAdjustmentsByTintMask ? mask : 1;
			roughness = saturate( lerp( 0.5, roughness, lerp( 1, TextureRoughnessContrast, weight ) ) * lerp( 1, TextureRoughnessBrightness, weight ) );
			o.Albedo = lerp( o.Albedo, AdjustColor( o.Albedo, Contrast, Brightness, HueShift, Saturation ), mask );
			SurfaceInput<Varyings> detailInput = i;
			detailInput.UvDdx = i.VaryingsDdx.Detail;
			detailInput.UvDdy = i.VaryingsDdy.Detail;
			float3 detail = AdjustColor( detailInput.Sample( Detail, i.Varyings.Detail ).rgb, DetailContrast, DetailBrightness, DetailHueShift, DetailSaturation );
			float amount = DetailBlendFactor * (MaskDetailTextureByTintMask == 1 ? mask : MaskDetailTextureByTintMask == 2 ? 1 - mask : 1);
			o.Albedo = lerp( o.Albedo, DetailBlendMode == 1 ? detail : o.Albedo * detail, amount );
		}
		o.Roughness = dot( roughness, float2( 0.5 ) );
		float sheen = ClothShading ? finish.y * (1 - o.Metalness) : 0;
		float3 dielectric = lerp( 0.04, saturate( SheenTintColor * sqrt( o.Albedo ) * SheenScale ), sheen );
		float3 specular = lerp( dielectric, o.Albedo, o.Metalness );
		if ( Iridescence )
		{
			float2 film = i.Sample( IridescentThicknessMask, uv ).rg;
			float hue = film.r + IridescentHueShift + IridescentFresnelStrength * saturate( 1 - dot( i.View, o.Normal ) );
			float3 rgb = saturate( abs( frac( hue + float3( 0, 2.0 / 3, 1.0 / 3 ) ) * 6 - 3 ) - 1 );
			specular *= lerp( 1, rgb, film.g * IridescentStrength );
		}
		return specular;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 roughness;
		ReadMaterial( i, o, roughness );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float2 roughness;
		float3 specular = ReadMaterial( i, o, roughness );
		float3 color;
#if PROGRAM == VFX_PROGRAM_PS && !defined( SURFACE_GPU_DRIVEN )
		if ( AnisotropicGloss )
		{
			float3 direction = SphericalProjectedAnisotropicTangents ? i.Varyings.GlossDirection : i.TangentV;
			ApplyDirectionalDecals( i.Position, i.ScreenPosition, o, roughness );
			color = LightDirectionalGloss( i, o, specular, roughness, direction, SphericalProjectedAnisotropicTangents ).Color( o );
		}
		else
#endif
		{
			o = lighting.ApplyDecals( o );
			color = lighting.LightMaterialWithSpecular( o, specular ).Color( o );
		}
		if ( FogEnabled && lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
}
