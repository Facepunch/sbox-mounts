import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlagOf( "translucent", "Translucent != 0" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct EnergyField : ISurface
{
	[Feature, Range( 0, 3 ), BlendMap( BlendMode.Opaque, BlendMode.Alpha, BlendMode.Premultiplied, BlendMode.Additive )] int Translucent;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DoNotCastShadows;
	[Feature] bool RgbWaveform;
	[Feature, ParameterKey( "SelfIllumCustomFlowTimer" )] bool UseCustomTimer;
	[Feature] bool PlayDirectlyAndClampPass1;
	bool FogEnabled = true;

	[Srgb] Texture2D Color;
	Texture2D FlowParameters;
	Texture2D SelfIllumFlowWaveform;
	Texture2D SelfIllumFlowWaveformPass2;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float BaseAlpha;
	float BaseFresnel;
	float SelfIllumFresnel;

	float3 WorldSpaceFlowOrigin;
	float WorldSpaceFlowScale = 1;
	float WorldSpaceFlowWeight;
	float2 SelfIllumMaskUVScale = 1;
	float2 SelfIllumMaskUVOffset;
	float2 SelfIllumFlowPhaseDetail01UVScale = 1;
	float2 SelfIllumFlowPhaseDetail01UVOffset;
	float SelfIllumFlowPhaseDetail01Strength = 1;
	float2 SelfIllumFlowPhaseDetail02UVScale = 1;
	float2 SelfIllumFlowPhaseDetail02UVOffset;
	float SelfIllumFlowPhaseDetail02Strength = 1;

	float DissolveReferenceValue;
	float DissolveEdgeDetailStrength;
	float DissolveEdgeDetailOffset;
	float DissolveEdgeSharpness = 50;
	float DissolveEdgeWidth;
	float DissolveEdgeIntensity;
	float3 DissolveEdgeColor = 1;

	float3 SelfIllumTint = 1;
	float SelfIllumOverallScale = 1;
	float SelfIllumBrightness;
	float SelfIllumFlowAmount;
	float SelfIllumFlowFrequency = 1;
	float SelfIllumFlowSpeed;
	float SelfIllumFlowPhaseDetailStrength = 1;
	float SelfIllumCustomFlowTimer;
	float DirectPlayValuePass1;

	float3 SelfIllumTintPass2 = 1;
	float SelfIllumOverallScalePass2 = 1;
	float SelfIllumBrightnessPass2;
	float SelfIllumFlowAmountPass2;
	float SelfIllumFlowFrequencyPass2 = 1;
	float SelfIllumFlowSpeedPass2;
	float SelfIllumFlowPhaseDetailStrengthPass2 = 1;
	float SelfIllumCustomFlowTimerPass2;

	float3 Glow( float3 wave, float amount, float3 tint, float scale, float brightness )
	{
		return lerp( 1, RgbWaveform ? wave / 3 : wave.rrr, amount ) * SrgbGammaToLinear( tint ) * (scale * exp2( brightness ));
	}

	float Fresnel( float facing, float exponent )
	{
		exponent += 0.00101;
		return pow( exponent >= 0 ? facing : 1 - facing, abs( exponent ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		float4 base = i.Sample( Color, uv );
		float detail = (i.Sample( FlowParameters, uv * SelfIllumFlowPhaseDetail01UVScale + SelfIllumFlowPhaseDetail01UVOffset ).b - 0.5) * SelfIllumFlowPhaseDetail01Strength
			+ (i.Sample( FlowParameters, uv * SelfIllumFlowPhaseDetail02UVScale + SelfIllumFlowPhaseDetail02UVOffset ).a - 0.5) * SelfIllumFlowPhaseDetail02Strength;
		float spatial = lerp( i.Sample( FlowParameters, uv ).g, 1 - distance( i.Position, WorldSpaceFlowOrigin ) / max( WorldSpaceFlowScale, 0.0001 ), WorldSpaceFlowWeight );
		float phase = spatial + detail * SelfIllumFlowPhaseDetailStrength;
		float phase2 = spatial + detail * SelfIllumFlowPhaseDetailStrengthPass2;
		float t = UseCustomTimer ? SelfIllumCustomFlowTimer : i.Time;
		float t2 = UseCustomTimer ? SelfIllumCustomFlowTimerPass2 : i.Time;
		float u = PlayDirectlyAndClampPass1 ? saturate( phase + 2 * DirectPlayValuePass1 - 1 ) : t * SelfIllumFlowSpeed + exp2( SelfIllumFlowFrequency ) * phase;
		float u2 = t2 * SelfIllumFlowSpeedPass2 + exp2( SelfIllumFlowFrequencyPass2 ) * phase2;
		float3 glow = Glow( i.Sample( SelfIllumFlowWaveform, float2( u, 0 ) ).rgb, SelfIllumFlowAmount, SelfIllumTint, SelfIllumOverallScale, SelfIllumBrightness )
			+ Glow( i.Sample( SelfIllumFlowWaveformPass2, float2( u2, 0 ) ).rgb, SelfIllumFlowAmountPass2, SelfIllumTintPass2, SelfIllumOverallScalePass2, SelfIllumBrightnessPass2 );

		float dissolve = base.a - DissolveReferenceValue - DissolveEdgeDetailStrength * (detail - DissolveEdgeDetailOffset);
		float edge = DissolveEdgeWidth > 0 ? saturate( 1 - abs( dissolve ) / DissolveEdgeWidth ) : 0;
		glow = (glow * i.VertexTint.rgb + DissolveEdgeColor * edge * DissolveEdgeIntensity) * i.Sample( FlowParameters, uv * SelfIllumMaskUVScale + SelfIllumMaskUVOffset ).r;
		float coverage = saturate( dissolve * DissolveEdgeSharpness );
		float facing = saturate( dot( i.View, i.Normal ) );
		float alpha = saturate( BaseAlpha * Fresnel( facing, BaseFresnel ) ) * coverage;
		o.Unlit = true;
		o.Additive = Translucent == 3;
		o.Albedo = 0;
		o.Emission = base.rgb * alpha + glow * (coverage * Fresnel( facing, SelfIllumFresnel ));
		o.Opacity = o.Additive ? 1 : alpha;
		o.Fog = FogEnabled;
	}
}
