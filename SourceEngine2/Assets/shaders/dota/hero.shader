import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct Hero : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D Masks1;
	Texture2D Masks2;
	Texture2D FresnelWarp;
	[Srgb] Texture2D Detail;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState g_WarpSampler;

	[Feature, ParameterKey( "Masks_1" )] bool HasMasks1;
	[Feature, ParameterKey( "Masks_2" )] bool HasMasks2;
	[Feature, ParameterKey( "Detail" )] bool HasDetail;
	[Feature] bool SeparateNormalTransform;
	[Feature] bool SeparateAlphaTransform;
	[Feature, ParameterKey( "AlphaTest" ), AlphaTest] bool Cutout;
	[Feature, ParameterKey( "Translucent" ), Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, ParameterKey( "AdditiveBlend" ), Blend( BlendMode.Additive )] bool Additive;
	[Feature, ParameterKey( "RenderBackfaces" ), TwoSided] bool Backfaces;

	float2 TexCoordScale = float2( 1, 1 );
	float2 TexCoordOffset;
	float TexCoordRotation;
	float2 DetailTexCoordScale = float2( 1, 1 );
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	float3 Detail1ColorTint = float3( 1, 1, 1 );
	float2 NormalTexCoordScale = float2( 1, 1 );
	float2 NormalTexCoordOffset;
	float NormalTexCoordRotation;
	float2 AlphaTexCoordScale = float2( 1, 1 );
	float2 AlphaTexCoordOffset;
	float AlphaTexCoordRotation;
	float FresnelModulatesAlpha;
	float DetailBlendFactor = 1;
	float DetailBlendToFull;
	float SpecularExponent = 32;
	float SpecularScale = 1;
	float SpecularBlendToFull;
	float SpecularExponentBlendToFull;
	float MetalnessBlendToFull;
	float SelfIllumBlendToFull;
	float RimLightScale = 1;
	float3 RimLightColor = float3( 1, 1, 1 );
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;

	// Scale each texture axis after rotating about the centre of the tile.
	static float2 TransformUv( float2 uv, float2 scale, float rotation, float2 offset )
	{
		float angle = radians( rotation );
		float2 axis = float2( cos( angle ), sin( angle ) );
		uv -= 0.5;
		return scale * float2( dot( uv, float2( axis.x, -axis.y ) ), dot( uv, axis.yx ) ) + 0.5 + offset;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = TransformUv( i.Uv, TexCoordScale, TexCoordRotation, TexCoordOffset );
		float4 color = i.Sample( Color, uv );
		float4 masks1 = HasMasks1 ? i.Sample( Masks1, uv ) : float4( 0, 0, 0, 0 );
		float4 masks2 = HasMasks2 ? i.Sample( Masks2, uv ) : float4( 0, 0, 0, 0 );
		float3 albedo = color.rgb * i.VertexTint.rgb;
		if ( HasDetail )
		{
			float detail = max( masks1.r, DetailBlendToFull ) * DetailBlendFactor;
			float2 detailUv = TransformUv( i.Uv, DetailTexCoordScale, DetailTexCoordRotation, DetailTexCoordOffset );
			albedo *= lerp( 1.0, 2.0 * Detail1ColorTint * i.Sample( Detail, detailUv ).rgb, detail );
		}

		float2 normalUv = SeparateNormalTransform ? TransformUv( i.Uv, NormalTexCoordScale, NormalTexCoordRotation, NormalTexCoordOffset ) : uv;
		float3 normalTs = ComputeNormalFromRGTexture( i.Sample( Normal, normalUv ).ag );
		o.Normal = TransformNormal( normalTs, i.Normal, i.TangentU, i.TangentV );
		float facing = saturate( dot( o.Normal, i.View ) );
		float3 warp = i.Sample( FresnelWarp, float2( facing, 0.5 ), g_WarpSampler ).rgb;
		float exponent = SpecularExponent * lerp( masks2.a, 1.0, SpecularExponentBlendToFull );
		o.Roughness = pow( 2.0 / ( 2.0 + max( 0.0, exponent ) ), 0.25 );
		o.SpecularScale = SpecularScale * lerp( masks2.r, 1.0, SpecularBlendToFull ) * warp.b;
		o.Metalness = max( masks1.b, MetalnessBlendToFull );
		float glow = max( masks1.a, SelfIllumBlendToFull );
		o.Albedo = albedo;
		o.DiffuseScale = 1.0 - glow;
		o.Emission = albedo * glow + RimLightColor * ( warp.r * masks2.g * RimLightScale );
		float alpha = color.a;
		if ( SeparateAlphaTransform )
			alpha = i.Sample( Color, TransformUv( i.Uv, AlphaTexCoordScale, AlphaTexCoordRotation, AlphaTexCoordOffset ) ).a;
		alpha *= lerp( 1.0, warp.b, FresnelModulatesAlpha );
		o.Opacity = i.VertexTint.a * ( Cutout || Translucent ? alpha : 1.0 ) * OpacityScale;
		o.AlphaTestReference = AlphaTestReference;
		o.Coverage = Cutout && alpha < AlphaTestReference ? 0.0 : 1.0;
		o.Additive = Additive;
	}
};
