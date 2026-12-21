import sbox.surface.v1;

public struct GlobalLitPaint
{
	public float3 Tint : TEXCOORD1;
}

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagIf( "alphatest", "AlphaTest" ),
	ShaderFlagIf( "translucent", "Translucent || AdditiveBlend || Mod2x" ),
	ShaderFlagIf( "DoNotCastShadows", "DoNotCastShadows" ),
	ShaderFlagIf( "overlay", "Overlay" ),
	ShaderFlagIf( "renderbackfaces", "RenderBackfaces" )]
public struct GlobalLit : ISurface
{
	typealias Varyings = GlobalLitPaint;
	[Srgb, Opacity] Texture2D Color;
	[Srgb( false ), ParameterKey( "Color" )] Texture2D ColorLinear;
	Texture2D Normal;
	Texture2D Specular;
	Texture2D TintMask;
	Texture2D AOMap;
	Texture2D ScrollSpeed;

	[Feature] bool SolidColor;
	[Feature] bool PaintVertexColors;
	[Feature] bool Fullbright;
	[Feature] bool AllowLightingOnTranslucent;
	[Feature] bool NormalMap;
	[Feature, ParameterKey( "Specular" )] bool HasSpecular;
	[Feature, Range( 0, 2 ), ParameterKey( "TintMask" )] int TintMode;
	[Feature, ParameterKey( "AOMap" )] bool UseAO;
	[Feature] bool HeightGradient;
	[Attribute( "AOGradientBottomColor" )] float3 GradientBottomColor = 1;
	float3 GradientTopColor = 1;
	float GradientColorMultiplier = 1;
	[ParameterKey( "flGradientRange" )] float GradientRange = 200;
	[Feature, Range( 0, 2 )] int ScrollUv;
	[Feature] bool ModulateSpecularByAlpha;
	[Feature, ParameterKey( "AlphaAnglePower" )] bool HasAlphaAnglePower;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	// Mod2x takes precedence when an overlay also requests additive blending.
	[Feature, ParameterKey( "Mod_2X" ), Blend( BlendMode.Mod2x )] bool Mod2x;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DoNotCastShadows;
	[Feature] bool Overlay;
	float2 TexCoordScale = float2( 1, 1 );
	float2 TexCoordOffset;
	float2 ScrollUvDirection = float2( 0, 1 );
	float ScrollUvSpeed = 1;
	float3 ColorTint = float3( 1, 1, 1 );
	float3 ColorTint2 = float3( 1, 1, 1 );
	float BumpStrength = 1;
	float SpecularIntensity = 1;
	float AlphaTestReference = 0.7;
	float AlphaAnglePower = 1;
	float OpacityScale = 1;

	public void Vertex( inout WorldVertexInput v, inout Varyings paint )
	{
		paint.Tint = PaintVertexColors ? SrgbGammaToLinear( paint.Tint ) : 1;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float2 scroll = ScrollUvDirection * ( i.Time * ScrollUvSpeed );
		if ( ScrollUv == 2 ) uv += scroll;
		float2 colorUv = ScrollUv == 1 ? uv + i.Sample( ScrollSpeed, uv ).g * scroll : uv;
		float4 color = SolidColor ? float4( 1, 1, 1, 1 ) : Mod2x ? i.Sample( ColorLinear, colorUv ) : i.Sample( Color, colorUv );
		float3 tint = ColorTint * i.VertexTint.rgb * i.Varyings.Tint;
		if ( TintMode != 0 ) tint = lerp( ColorTint2, tint, i.Sample( TintMask, uv ).g );
		o.Albedo = color.rgb * tint;
		if ( HeightGradient )
		{
			float height = GradientRange != 0 ? saturate( i.Position.z / GradientRange ) : 1;
			float3 gradient = lerp( GradientBottomColor * GradientColorMultiplier, GradientTopColor, height );
			o.Albedo = saturate( o.Albedo * gradient );
		}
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
		// Masked scrolling moves the color behind a stationary alpha mask.
		float alpha = Translucent && ScrollUv == 1 && !SolidColor ? i.Sample( Color, uv ).a : color.a;
		o.Opacity = ( Translucent || AlphaTest ? alpha : 1.0 ) * OpacityScale * i.VertexTint.a;
		if ( HasAlphaAnglePower && AlphaAnglePower > 0 )
			o.Opacity *= pow( saturate( abs( dot( i.CameraDirection, o.Normal ) ) ), AlphaAnglePower );
		o.AlphaTestReference = AlphaTestReference;
		o.Coverage = AlphaTest && alpha < AlphaTestReference ? 0 : 1;
		o.Unlit = Fullbright || ( Translucent && !AllowLightingOnTranslucent );
		o.Additive = AdditiveBlend && !Mod2x;
		o.OverlayMode = Mod2x ? 3 : 0;
	}
};
