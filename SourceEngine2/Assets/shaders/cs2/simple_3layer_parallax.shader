import sbox.surface.v1;

// Evaluated once per surface sample and shared by the direct lights.
static float3 directTransmission;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "SupportsLightmapping" ), ShaderFlag( "NeedsLightProbe" ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct LayeredParallax : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TintMask;
	Texture2D Layer0Mask;
	[Srgb] Texture2D Layer1Color;
	[Srgb] Texture2D Layer2Color;
	TextureCube Layer2Cubemap;
	[Srgb] Texture2D TransmissiveMask;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState OcclusionSampler;
	[Sampler( Filter.Anisotropic, Address.Wrap, 8 )] SamplerState WrapSampler;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState ClampSampler;
	int TextureAddressModeU;
	int TextureAddressModeV;
	[Feature] bool DoNotCastShadows;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool SecondLayerCubemap;
	[Feature] bool MetalnessTexture;
	[Feature] bool TransmissiveBackfaceNdotl;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Color] float3 ColorTint = 1;
	float Metalness;
	float Layer1Offset;
	float Layer2Offset;
	float Layer1RefractionAmount;
	float Layer2RefractionAmount;
	float Layer1RoughnessBlurMin;
	float Layer1RoughnessBlurMax;
	float Layer2RoughnessBlurMin;
	float Layer2RoughnessBlurMax;
	float Layer1EmissiveLevel;
	float Layer2EmissiveLevel;
	float Layer2EmissiveFresnel;
	float3 Layer1EmissiveTint = 1;
	float3 Layer2EmissiveTint = 1;

	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Fog = FogEnabled;
		if ( TextureAddressModeU == 2 && TextureAddressModeV == 2 )
			EvaluateLayers( i, o, ClampSampler );
		else
			EvaluateLayers( i, o, WrapSampler );
	}

	void EvaluateLayers( SurfaceInput i, inout SurfaceOutput o, SamplerState filtering )
	{
		float4 front = i.Sample( Color, i.Uv, filtering );
		float3 packed = i.Sample( Normal, i.Uv, filtering ).rgb;
		float2 oct = float2( packed.r + packed.g - 1.00392163, packed.r - packed.g );
		float3 normal = normalize( float3( oct, 1 - abs( oct.x ) - abs( oct.y ) ) );
		o.Normal = i.ToWorld( float3( normal.x, -normal.y, normal.z ) );
		o.Roughness = packed.b;
		float facing = saturate( dot( i.View, i.FrontFace ? i.Normal : -i.Normal ) );
		// The material expresses its layer offsets in 1/1024 UV units at unit tangent slope.
		float2 slope = float2( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ) )
			* ( pow( facing, 0.7 ) / ( 1024 * max( facing, 1e-6 ) ) );
		float2 bump = normal.xy;
		float4 middle = SampleLayer( i, Layer1Color, i.Uv + slope * Layer1Offset + bump * Layer1RefractionAmount,
			lerp( Layer1RoughnessBlurMin, Layer1RoughnessBlurMax, packed.b ), filtering );
		float backBlur = lerp( Layer2RoughnessBlurMin, Layer2RoughnessBlurMax, packed.b );
		float3 back = SampleLayer( i, Layer2Color, i.Uv + slope * Layer2Offset + bump * Layer2RefractionAmount,
			backBlur, filtering ).rgb;

		float frontMask = i.Sample( Layer0Mask, i.Uv, filtering ).r;
		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv, filtering ).r : 1;
		float3 tint = lerp( 1, SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb, tintMask );
		o.Albedo = lerp( lerp( back, middle.rgb, middle.a ), front.rgb, frontMask ) * tint;
		float3 backEmission = back * Layer2EmissiveTint * Layer2EmissiveLevel * pow( saturate( facing ), Layer2EmissiveFresnel );
		if ( SecondLayerCubemap )
			backEmission *= i.SampleLevel( Layer2Cubemap, -i.View + float3( bump * Layer2RefractionAmount, 0 ), backBlur, filtering ).rgb;
		o.Emission = tint * (1 - frontMask) * lerp( backEmission, middle.rgb * Layer1EmissiveTint * Layer1EmissiveLevel, middle.a );
		o.Metalness = ( MetalnessTexture ? front.a : Metalness ) * frontMask;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv, OcclusionSampler ).r;
		if ( TransmissiveBackfaceNdotl )
			directTransmission = o.Albedo * i.Sample( TransmissiveMask, i.Uv, filtering ).r;
	}

	public float3 Light( SurfaceOutput o, SurfaceInput i, LightSample light )
	{
		if ( !TransmissiveBackfaceNdotl ) return 0;
		float back = saturate( -dot( i.Normal, light.Direction ) );
		return directTransmission * light.Color * ( back * light.Attenuation * light.Visibility );
	}

	float4 SampleLayer( SurfaceInput i, MaterialTexture2D layer, float2 uv, float bias, SamplerState filtering )
	{
		if ( kSampleWithGradients || i.Gradients )
		{
			float scale = exp2( bias );
			return i.SampleGrad( layer, uv, i.UvDdx * scale, i.UvDdy * scale, filtering );
		}
		return layer.SampleBias( filtering, uv, bias );
	}
}
