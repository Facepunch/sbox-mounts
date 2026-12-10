import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct GlobalLit : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;
	Texture2D TintMask;
	Texture2D AOMap;
	Texture2D ScrollSpeed;

	[Feature] bool SolidColor;
	[Feature] bool Fullbright;
	[Feature] bool AllowLightingOnTranslucent;
	[Feature] bool NormalMap;
	[Feature, ParameterKey( "Specular" )] bool HasSpecular;
	[Feature, Range( 0, 2 ), ParameterKey( "TintMask" )] int TintMode;
	[Feature, ParameterKey( "AOMap" )] bool UseAO;
	[Feature, Range( 0, 2 )] int ScrollUv;
	[Feature] bool ModulateSpecularByAlpha;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;
	float2 TexCoordScale = float2( 1, 1 );
	float2 TexCoordOffset;
	float2 ScrollUvDirection;
	float ScrollUvSpeed;
	float3 ColorTint = float3( 1, 1, 1 );
	float BumpStrength = 1;
	float SpecularIntensity = 1;
	float AlphaTestReference = 0.5;
	float OpacityScale = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		float2 colorUv = uv;
		float2 scroll = float2( 0, 1 );
		if ( ScrollUv != 0 )
		{
			scroll = i.Sample( ScrollSpeed, uv ).rg;
			colorUv += scroll.r * ScrollUvDirection * ( i.Time * ScrollUvSpeed );
			if ( ScrollUv == 2 ) uv = colorUv;
		}
		float4 color = SolidColor ? float4( 1, 1, 1, 1 ) : i.Sample( Color, colorUv );
		float tint = TintMode == 0 ? 1 : i.Sample( TintMask, uv ).g;
		o.Albedo = color.rgb * ColorTint * lerp( 1.0, i.VertexTint.rgb, tint );
		if ( NormalMap )
		{
			float3 normal = ComputeNormalFromRGTexture( i.Sample( Normal, uv ).ag );
			normal.xy *= BumpStrength;
			o.Normal = TransformNormal( normalize( normal ), i.Normal, i.TangentU, i.TangentV );
		}
		o.Specular = HasSpecular;
		if ( HasSpecular )
		{
			float3 mask = i.Sample( Specular, uv ).rgb;
			o.SpecularScale = mask.r * SpecularIntensity * ( ModulateSpecularByAlpha ? color.a * i.VertexTint.a : 1 );
			o.Emission = mask.g * o.Albedo;
		}
		if ( UseAO ) o.AmbientOcclusion = i.Sample( AOMap, uv ).r;
		float alpha = Translucent && ScrollUv != 0 ? scroll.g : color.a;
		o.Opacity = ( Translucent || AlphaTest ? alpha : 1.0 ) * OpacityScale * i.VertexTint.a;
		o.AlphaTestReference = AlphaTestReference;
		o.Coverage = AlphaTest && alpha < AlphaTestReference ? 0 : 1;
		o.Unlit = Fullbright || ( Translucent && !AllowLightingOnTranslucent );
		o.Additive = AdditiveBlend;
	}
};
