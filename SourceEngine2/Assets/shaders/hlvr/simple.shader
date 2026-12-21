import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" )]
public struct Simple : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;

	[Feature] bool ScaleNormalMap;
	[Feature] bool MetalnessTexture;
	[Feature] bool AmbientOcclusionTexture;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature] bool SecondaryUv;
	[Feature, ParameterKey( "ForceUv2" )] bool ForceSecondary;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature, ParameterKey( "Notint" )] bool NoTint;
	bool UseSecondaryUvForAmbientOcclusion = true;
	bool UseSecondaryUvForTintMask = true;
	float NormalMapScaleFactor = 1;
	float AmbientOcclusionDirectDiffuse = 1;
	float AmbientOcclusionDirectSpecular = 1;
	float Metalness;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	float OpacityScale = 1;
	float FadeExponent = 1;
	float ModelTintAmount = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordCenter = 0.5;
	float2 TexCoordScrollSpeed;
	float TexCoordRotation;
	[Color] float3 ColorTint = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float s, c;
		sincos( radians( TexCoordRotation ), s, c );
		float2x2 rotation = float2x2( c, -s, s, c );
		SurfaceInput primary = i;
		float2 uv = mul( rotation, i.Uv * TexCoordScale - TexCoordCenter ) + TexCoordCenter + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		primary.UvDdx = mul( rotation, i.UvDdx * TexCoordScale );
		primary.UvDdy = mul( rotation, i.UvDdy * TexCoordScale );
		float4 color = primary.Sample( Color, uv );
		float3 normal = primary.Sample( Normal, uv ).rgb;
		float3 tint = NoTint ? 1.0 : SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		if ( UseTintMask )
		{
			float mask = ForceSecondary || ( SecondaryUv && UseSecondaryUvForTintMask ) ? i.Sample( TintMask, i.Uv2 ).r : primary.Sample( TintMask, uv ).r;
			tint = lerp( 1.0, tint, mask );
		}

		o.Albedo = color.rgb * tint;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		if ( ScaleNormalMap ) o.Normal = normalize( lerp( i.Normal, o.Normal, NormalMapScaleFactor ) );
		o.Roughness = normal.b;
		o.Metalness = MetalnessTexture ? color.a : Metalness;
		o.AmbientOcclusion = 1;
		if ( AmbientOcclusionTexture )
		{
			// When metalness occupies color alpha, occlusion moves into its own texture.
			o.AmbientOcclusion = color.a;
			if ( MetalnessTexture )
				o.AmbientOcclusion = ForceSecondary || ( SecondaryUv && UseSecondaryUvForAmbientOcclusion ) ? i.Sample( AmbientOcclusion, i.Uv2 ).r : primary.Sample( AmbientOcclusion, uv ).r;
		}
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;
		float fade = pow( i.VertexTint.a, FadeExponent );
		o.Opacity = fade * ( AlphaTest || Translucent ? color.a : 1.0 );
		if ( Translucent ) o.Opacity *= OpacityScale;
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;
	}
}
