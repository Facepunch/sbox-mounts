import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagIf( "translucent", "Translucent" ), ShaderFlagIf( "alphatest", "AlphaTest" )]
public struct UnderlordEffect : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D FXMask;
	Texture2D FXTexture;
	[Feature] bool UseUnderlordsFX;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;

	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float3 ColorTint = 1;
	float OpacityScale = 1;
	float AlphaTestReference = 0.5;
	float2 BaseUVScroll;
	float2 FXUVScale = 1;
	float2 FXUVScroll;
	float FXUVDistort;
	float FXEdge = 1;
	float FXPulseDepth = 1;
	float FXPulseSpeed = 1;
	float FXRGBBlend;
	float FXAlphaBlend;
	float FXAlphaFXMaskBlend;
	float EmissionFXIntensity = 1;
	float3 EmissionFXColor = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		float2 colorUv = uv;
		float effect = 0;
		float opacityMask = 1;
		if ( UseUnderlordsFX )
		{
			float2 mask = i.Sample( FXMask, uv ).rg;
			float3 noise = i.SampleGrad( FXTexture, uv * FXUVScale + i.Time * FXUVScroll,
				i.UvDdx * TexCoordScale * FXUVScale, i.UvDdy * TexCoordScale * FXUVScale ).rgb;
			colorUv += i.Time * BaseUVScroll + ( noise.rg - 0.5 ) * FXUVDistort * mask.r;
			float pulse = 1 + sin( i.Time * FXPulseSpeed ) * FXPulseDepth;
			effect = saturate( ( noise.b * pulse - FXEdge ) * mask.r );
			opacityMask = lerp( 1, mask.g, saturate( FXAlphaFXMaskBlend ) );
		}
		float4 color = i.SampleGrad( Color, colorUv, i.UvDdx * TexCoordScale, i.UvDdy * TexCoordScale );
		o.Albedo = max( 0, color.rgb + effect * FXRGBBlend ) * ColorTint * i.VertexTint.rgb;
		o.Emission = SrgbGammaToLinear( EmissionFXColor ) * ( effect * EmissionFXIntensity );
		float alpha = saturate( ( color.a + effect * FXAlphaBlend ) * opacityMask * OpacityScale ) * i.VertexTint.a;
		o.Opacity = Translucent || AlphaTest ? alpha : 1;
		o.AlphaTestReference = AlphaTestReference;
		o.Coverage = AlphaTest && alpha < AlphaTestReference ? 0 : 1;
	}
};
