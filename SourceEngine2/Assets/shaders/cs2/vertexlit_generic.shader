import sbox.surface.v1;
#include "specular.slangh"
#include "surface_layers.slangh"

SamplerState WrapUBorderV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( BORDER ); >;
SamplerState MirrorUClampV < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( MIRROR ); AddressV( CLAMP ); >;

public struct VertexLitUvs
{
	public float2 Primary;
	public float2 Normal;
	public float2 Detail : TEXCOORD1;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), DepthBias( 250, 0.5 ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct VertexLitGeneric : ISurface
{
	typealias Varyings = VertexLitUvs;

	[Feature] bool DoNotCastShadows;
	[Feature, ParameterKey( "DepthBias" ), DepthBias] bool DepthBiasEnabled;
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	[ParameterKey( "Metalness" )] Texture2D MetalnessMap;
	Texture2D TintMask;
	Texture2D Detail;
	Texture2D NormalDetail;
	Texture2D DetailMask;
	[Srgb] Texture2D Decal;
	[Srgb] Texture2D SelfIllumMask;

	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, ParameterKey( "Notint" )] bool NoTint;
	[Feature, ParameterKey( "ForceUv2" )] bool ForceUv2;
	[Feature, ParameterKey( "DecalTexture" )] bool UseDecal;
	[Feature, ParameterKey( "DecalBlendMode" )] bool MultiplyDecal;
	[Feature, ParameterKey( "DetailTexture" ), Range( 0, 4 )] int DetailMode;
	[Feature, ParameterKey( "SelfIllum" )] bool SelfIllum;
	[Feature, ParameterKey( "ScaleNormalMap" )] bool ScaleNormalMap;
	bool FogEnabled = true;
	[Feature] bool SpecularDirect;
	[Feature] bool SpecularIndirect;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;

	[ParameterKey( "UseSecondaryUvForDetailTexture" )] bool SecondaryDetail = true;
	[ParameterKey( "UseSecondaryUvForDetailMask" )] bool SecondaryDetailMask = true;
	[ParameterKey( "UseSecondaryUvForDecal" )] bool SecondaryDecal = true;
	[ParameterKey( "UseSecondaryUvForTintMask" )] bool SecondaryTint;
	[ParameterKey( "UseSecondaryUvForSelfIllum" )] bool SecondaryIllum;

	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;

	float2 TexCoordScale = 1;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;
	float2 NormalTexCoordScale = 1;
	float2 NormalTexCoordOffset;
	float2 NormalTexCoordCenter = 0.5;
	float NormalTexCoordRotation;
	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float DetailBlendFactor = 1;
	float DetailBlendToFull;
	float DetailNormalStrength = 1;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float BumpStrength = 1;
	float NormalMapScaleFactor = 1;
	float AmbientOcclusionScale;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	float FadeExponent = 1;
	float OpacityScale = 1;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumBrightness;
	float SelfIllumScale = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 SelfIllumScrollSpeed;

	public void Vertex( inout WorldVertexInput v, inout VertexLitUvs uv )
	{
		uv.Primary = RotateTextureUv( v.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset + v.Time * TexCoordScrollSpeed;
		float2 scaled = ( v.Uv - NormalTexCoordCenter ) * NormalTexCoordScale;
		uv.Normal = RotateTextureUv( scaled, NormalTexCoordRotation ) + NormalTexCoordCenter + NormalTexCoordOffset;
		// The secondary transform's second row adds the rotated X pivot contribution.
		uv.Normal.y += 2.0 * sin( radians( NormalTexCoordRotation ) ) * NormalTexCoordScale.x * NormalTexCoordCenter.x;
		if ( DetailMode > 0 )
		{
			float2 sourceUv = UseDecal && SecondaryDetail ? uv.Detail : v.Uv;
			uv.Detail = DetailTextureUv( sourceUv, DetailTexCoordScale, DetailTexCoordRotation, DetailTexCoordOffset );
		}
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<VertexLitUvs> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );
		return FinishSpecular( lighting, o, lighting.LightMaterial( o ), SpecularDirect, SpecularIndirect );
	}

	public void Evaluate( SurfaceInput<VertexLitUvs> i, inout SurfaceOutput o )
	{
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateMaterial( i, o, ClampSampler );
		else if ( TextureAddressModeU == 1 && TextureAddressModeV == 2 )
			EvaluateMaterial( i, o, MirrorUClampV );
		else if ( TextureAddressModeU == 0 && TextureAddressModeV == 3 )
			EvaluateMaterial( i, o, WrapUBorderV );
		else
			EvaluateMaterial( i, o, g_MaterialFiltering );
	}

	void EvaluateMaterial( SurfaceInput<VertexLitUvs> i, inout SurfaceOutput o, SamplerState filtering )
	{
		float2 uv = i.Varyings.Primary;
		float4 color = i.Sample( Color, uv, filtering );
		float3 tint = NoTint ? 1.0 : SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float2 tintUv = UseDecal && SecondaryTint ? i.Uv2 : uv;
		float tintWeight = UseTintMask ? i.Sample( TintMask, tintUv, filtering ).r : 1.0;
		o.Albedo = color.rgb * lerp( 1.0, tint, tintWeight );

		float3 packed = i.Sample( Normal, i.Varyings.Normal, filtering ).rgb;
		o.Normal = normalize( lerp( i.Normal, i.NormalFromHemiOctahedron( packed.rg ), ScaleNormalMap ? NormalMapScaleFactor : BumpStrength ) );
		o.Roughness = packed.b;
		o.Fog = FogEnabled;
		o.Specular = SpecularDirect || SpecularIndirect;
		o.Metalness = i.Sample( MetalnessMap, uv, filtering ).g;
		float ao = i.Sample( AmbientOcclusion, ForceUv2 || UseDecal ? i.Uv2 : i.Uv, filtering ).r;
		o.AmbientOcclusion = AmbientOcclusionScale > 0 ? min( lerp( 1.0, 2.0 * ao, AmbientOcclusionScale ), 1.0 ) : ao;
		o.AmbientOcclusionDirectDiffuse = 0;
		float fade = pow( i.VertexTint.a, max( FadeExponent, 0.0001 ) );
		o.Opacity = Translucent ? fade * color.a * OpacityScale : ( AlphaTest ? color.a : 1.0 );
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;

		if ( SelfIllum )
		{
			float2 illumUv = ( UseDecal && SecondaryIllum ? i.Uv2 : uv ) + frac( i.Time * SelfIllumScrollSpeed );
			float3 mask = i.Sample( SelfIllumMask, illumUv, filtering ).rgb;
			o.Emission = mask * exp2( SelfIllumBrightness ) * saturate( SelfIllumScale )
				* SrgbGammaToLinear( SelfIllumTint ) * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor );
		}

		if ( DetailMode > 0 )
		{
			float2 detailUv = i.Varyings.Detail;
			float2 maskUv = ( UseDecal ? SecondaryDetailMask : ForceUv2 ) ? i.Uv2 : uv;
			float mask = max( i.Sample( DetailMask, maskUv, filtering ).r, DetailBlendToFull ) * DetailBlendFactor;
			if ( DetailMode == 1 )
				o.Albedo *= lerp( 1.0, i.Sample( Detail, detailUv, filtering ).rgb * 1.9922, mask );
			if ( DetailMode == 2 || DetailMode == 4 )
			{
				o.Albedo = OverlayDetail( o.Albedo, i.Sample( Detail, detailUv, filtering ).rgb, mask );
			}
			if ( DetailMode >= 3 )
			{
				float3 detailNormal = i.NormalFromHemiOctahedron( i.Sample( NormalDetail, detailUv, filtering ).rg );
				o.Normal = BlendDetailNormal( o.Normal, i.Normal, detailNormal, mask * DetailNormalStrength );
			}
		}

		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );

		if ( UseDecal )
		{
			float4 decal = i.Sample( Decal, SecondaryDecal ? i.Uv2 : uv, filtering );
			o.Albedo = BlendDecal( o.Albedo, decal, MultiplyDecal );
		}
	}
}
