import sbox.surface.v1;

public struct FoliagePaint
{
	public float4 Color : COLOR0;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" )]
public struct Foliage : ISurface
{
	typealias Varyings = FoliagePaint;

	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	[Srgb] Texture2D TransmissiveColor;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DontFlipBackfaceNormals;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, ParameterKey( "TransmissiveBackfaceNdotl" )] bool Backlight;
	[Feature] bool UseAlbedoForTransmissive;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float AlphaTestReference = 0.5;
	float AlphaBoostDistance = 20000;
	float AlphaBoostStrength = 3;
	float GrazingAngleMask;
	float AntiAliasedEdgeStrength = 1;
	float HeightGradientAmount;
	float HeightGradientPower = 1;
	float VertexAmbientOcclusionAmount;
	float VertexAmbientOcclusionPower = 1;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv ).r : 1.0;
		o.Albedo = color.rgb * lerp( 1.0, tint, tintMask );

		float3 packed = i.Sample( Normal, i.Uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		if ( DontFlipBackfaceNormals && !i.FrontFace )
			o.Normal = reflect( o.Normal, i.Normal );
		o.Roughness = packed.b;
		float vertexAo = pow( clamp( i.Varyings.Color.a, 0.001, 1.0 ), VertexAmbientOcclusionPower );
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv ).r * lerp( 1.0, vertexAo, VertexAmbientOcclusionAmount );
		o.AmbientOcclusionDirectDiffuse = 0;
		o.DiffuseScale = 1.0 + HeightGradientAmount * pow( clamp( i.Varyings.Color.r, 0.001, 1.0 ), HeightGradientPower );

		if ( AlphaTest )
		{
			float grazing = pow( max( abs( dot( i.View, i.FaceNormal ) ), 1e-6 ), GrazingAngleMask );
			float boost = lerp( 1.0, AlphaBoostStrength, saturate( i.ViewDistance / max( AlphaBoostDistance, 0.001 ) ) );
			o.Opacity = color.a * grazing * boost;
			o.AlphaTestReference = AlphaTestReference;
			o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		}

		if ( Backlight )
		{
			o.BackfaceTransmission = true;
			o.Transmission = UseAlbedoForTransmissive ? o.Albedo : i.Sample( TransmissiveColor, i.Uv ).rgb * tint;
		}
	}
}
