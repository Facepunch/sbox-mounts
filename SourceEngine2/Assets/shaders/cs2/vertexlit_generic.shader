import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" )]
public struct VertexLitGeneric : ISurface
{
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
	[Feature] bool SpecularDirect;
	[Feature] bool SpecularIndirect;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;

	[ParameterKey( "UseSecondaryUvForAmbientOcclusion" )] bool SecondaryAo = true;
	[ParameterKey( "UseSecondaryUvForDetailTexture" )] bool SecondaryDetail = true;
	[ParameterKey( "UseSecondaryUvForDetailMask" )] bool SecondaryDetailMask = true;
	[ParameterKey( "UseSecondaryUvForDecal" )] bool SecondaryDecal = true;
	[ParameterKey( "UseSecondaryUvForTintMask" )] bool SecondaryTint;
	[ParameterKey( "UseSecondaryUvForSelfIllum" )] bool SecondaryIllum;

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
	float FadeExponent = 1;
	float OpacityScale = 1;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumBrightness;
	float SelfIllumScale = 1;
	[Color] float3 SelfIllumTint = 1;
	float2 SelfIllumScrollSpeed;

	static float2 Rotate( float2 uv, float degrees )
	{
		float s, c;
		sincos( radians( degrees ), s, c );
		return float2( c * uv.x - s * uv.y, s * uv.x + c * uv.y );
	}

	float2 ChooseUv( float2 primary, float2 secondary, bool useSecondary )
	{
		return ForceUv2 || ( UseDecal && useSecondary ) ? secondary : primary;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		if ( !SpecularDirect ) light.Specular = 0;
		if ( !SpecularIndirect ) light.IndirectSpecular = 0;

		float3 color = light.Color( o );
		if ( lighting.FogEnabled() ) color = lighting.Fog( color );
		return float4( lighting.VolumetricFog( color ), o.Opacity );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = Rotate( i.Uv * TexCoordScale - TexCoordCenter, TexCoordRotation )
			+ TexCoordCenter + TexCoordOffset + frac( i.Time * TexCoordScrollSpeed );
		float4 color = i.Sample( Color, uv );
		float3 tint = NoTint ? 1.0 : SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float tintWeight = UseTintMask ? i.Sample( TintMask, ChooseUv( uv, i.Uv2, SecondaryTint ) ).r : 1.0;
		o.Albedo = color.rgb * lerp( 1.0, tint, tintWeight );

		float2 scaled = ( i.Uv - NormalTexCoordCenter ) * NormalTexCoordScale;
		float2 normalUv = Rotate( scaled, NormalTexCoordRotation ) + NormalTexCoordCenter + NormalTexCoordOffset;
		// The secondary transform's second row adds the rotated X pivot contribution.
		normalUv.y += 2.0 * sin( radians( NormalTexCoordRotation ) ) * NormalTexCoordScale.x * NormalTexCoordCenter.x;
		float3 packed = i.Sample( Normal, normalUv ).rgb;
		o.Normal = normalize( lerp( i.Normal, i.NormalFromHemiOctahedron( packed.rg ), ScaleNormalMap ? NormalMapScaleFactor : BumpStrength ) );
		o.Roughness = packed.b;
		o.Specular = SpecularDirect || SpecularIndirect;
		o.Metalness = i.Sample( MetalnessMap, uv ).g;
		float ao = i.Sample( AmbientOcclusion, ChooseUv( i.Uv, i.Uv2, SecondaryAo ) ).r;
		o.AmbientOcclusion = AmbientOcclusionScale > 0 ? min( lerp( 1.0, 2.0 * ao, AmbientOcclusionScale ), 1.0 ) : ao;
		o.AmbientOcclusionDirectDiffuse = 0;
		float fade = pow( i.VertexTint.a, max( FadeExponent, 0.0001 ) );
		o.Opacity = Translucent ? fade * color.a * OpacityScale : ( AlphaTest ? color.a : 1.0 );
		o.AlphaTestReference = AlphaTestReference;

		if ( SelfIllum )
		{
			float2 illumUv = ChooseUv( uv, i.Uv2, SecondaryIllum ) + frac( i.Time * SelfIllumScrollSpeed );
			float3 mask = i.Sample( SelfIllumMask, illumUv ).rgb;
			o.Emission = mask * exp2( SelfIllumBrightness ) * saturate( SelfIllumScale )
				* SrgbGammaToLinear( SelfIllumTint ) * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor );
		}

		if ( DetailMode > 0 )
		{
			float2 detailUv = ChooseUv( i.Uv, i.Uv2, SecondaryDetail );
			detailUv = Rotate( detailUv - 0.5, DetailTexCoordRotation ) * DetailTexCoordScale + 0.5 + DetailTexCoordOffset;
			float mask = max( i.Sample( DetailMask, ChooseUv( uv, i.Uv2, SecondaryDetailMask ) ).r, DetailBlendToFull ) * DetailBlendFactor;
			if ( DetailMode == 1 )
				o.Albedo *= lerp( 1.0, i.Sample( Detail, detailUv ).rgb * 1.9922, mask );
			if ( DetailMode == 2 || DetailMode == 4 )
			{
				float3 detail = i.Sample( Detail, detailUv ).rgb * 0.9961;
				float3 gamma = SrgbLinearToGamma( o.Albedo );
				float3 overlay = lerp( 2.0 * detail * gamma, 1.0 - 2.0 * ( 1.0 - detail ) * ( 1.0 - gamma ), step( 0.5, gamma ) );
				o.Albedo = lerp( o.Albedo, SrgbGammaToLinear( overlay ), mask );
			}
			if ( DetailMode >= 3 )
			{
				float3 detailNormal = i.NormalFromHemiOctahedron( i.Sample( NormalDetail, detailUv ).rg );
				float3 perturbation = detailNormal - i.Normal * dot( detailNormal, i.Normal );
				o.Normal = normalize( o.Normal + perturbation * dot( o.Normal, i.Normal ) * mask * DetailNormalStrength );
			}
		}

		if ( UseDecal )
		{
			float4 decal = i.Sample( Decal, ChooseUv( uv, i.Uv2, SecondaryDecal ) );
			o.Albedo = MultiplyDecal ? o.Albedo * decal.rgb : lerp( o.Albedo, decal.rgb, decal.a );
		}
	}
}
