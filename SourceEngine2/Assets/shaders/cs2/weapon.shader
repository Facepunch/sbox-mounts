import sbox.surface.v1;
#include "surface_layers.slangh"

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Weapon : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	[ParameterKey( "Metalness" ), Srgb( false )] Texture2D RoughnessMetalness;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[Srgb] Texture2D SelfIllumMask;
	[Feature] bool SelfIllum;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumBrightness;
	float SelfIllumScale = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 SelfIllumScrollSpeed;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature] bool DoNotCastShadows;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, AlphaTest] bool AlphaTest;
	[Attribute( "IronSight" )] float IronSight;
	float OpacityScale = 1;
	float AlphaTestReference = 0.5;
	float2 MetalnessRemapRange = float2( 0, 1 );
	float MetalnessTransitionBias = 2;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float TexCoordRotation;
	float2 TexCoordScrollSpeed;
	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = RotateTextureUv( i.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float4 color = i.Sample( Color, uv );
		float2 packed = i.Sample( RoughnessMetalness, uv ).rg;
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		float tintWeight = UseTintMask ? i.Sample( TintMask, uv ).r : 1.0;
		o.Albedo = color.rgb * lerp( 1.0, tint, tintWeight );
		if ( SelfIllum )
		{
			float2 maskUv = uv + frac( i.Time * SelfIllumScrollSpeed );
			float3 mask = i.Sample( SelfIllumMask, maskUv ).rgb;
			o.Emission = mask * exp2( SelfIllumBrightness ) * saturate( SelfIllumScale )
				* SrgbGammaToLinear( SelfIllumTint ) * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor );
		}
		o.Normal = i.NormalFromHemiOctahedron( i.Sample( Normal, uv ).rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace ) o.Normal = reflect( o.Normal, i.Normal );
		o.Roughness = packed.r;
		o.Metalness = lerp( MetalnessRemapRange.x, MetalnessRemapRange.y, packed.g );
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;
		o.Opacity = i.VertexTint.a * ( Translucent || AlphaTest ? color.a : 1 );
		// The viewmodel drives $ent_ironsight on the translucent scope glass.
		if ( Translucent ) o.Opacity *= OpacityScale * (1 - IronSight);
		o.AlphaTestReference = AlphaTestReference;
		o.OpacityUvScale = TexCoordScale;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight lit = lighting.LightMaterialWithSpecular( o, lerp( 0.02, o.Albedo, o.Metalness ) );
		lit.DiffuseColor = o.Albedo * pow( saturate( 1 - o.Metalness ), MetalnessTransitionBias );
		float3 color = lit.Color( o );
		if ( FogEnabled && lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
}
