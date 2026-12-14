import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Stream( Stream.SecondaryUv ), ShaderFlag( "NeedsLightProbe" )]
public struct BloodySimple : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	[Feature] bool SelfIllum;
	[Srgb] Texture2D SelfIllumMask;
	[Color] float3 SelfIllumTint = 1;
	float SelfIllumScale = 1;
	float SelfIllumBrightness;
	float SelfIllumAlbedoFactor = 1;
	float2 SelfIllumScrollSpeed;

	[Feature] bool SupportsDecals;
	[Attribute( "D_DECALS_ENABLED" )] bool DecalsEnabled;
	[Attribute( "DecalBlendMask" )] Texture2D BlendMask;
	[Attribute( "DecalBlendMask" ), Sampler( Filter.Trilinear, Address.Clamp )] SamplerState MaskSampler;
	[Srgb] Texture2D ColorBlood;
	Texture2D NormalBlood;
	[Srgb] Texture2D SelfIllumMaskBlood;
	float3 BloodColor = float3( 0.3, 0, 0 );
	float3 BloodSelfIllumTint = float3( 0.3, 0, 0 );
	float BloodMetalness;
	bool BloodUseUV2 = true;
	int DecalSlot;
	int DecalSlots = 1;
	float DecalTileFactor = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float3 normal = i.Sample( Normal, i.Uv ).rgb;
		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Metalness = color.a;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv ).r;
		if ( SelfIllum )
		{
			float2 uv = i.Uv + frac( i.Time * SelfIllumScrollSpeed );
			o.Emission = i.Sample( SelfIllumMask, uv ).rgb * SrgbGammaToLinear( SelfIllumTint )
				* exp2( SelfIllumBrightness ) * SelfIllumScale * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor );
		}

		if ( !SupportsDecals || !DecalsEnabled ) return;

		float2 grid = float2( DecalSlots > 1 ? 2 : 1, DecalSlots > 2 ? 2 : 1 );
		float2 slot = float2( DecalSlot & 1, ( DecalSlot >> 1 ) & 1 );
		float2 uv = ( ( BloodUseUV2 ? i.Uv2 : i.Uv ) + slot ) / grid;
		float4 mask = BlendMask.SampleLevel( MaskSampler, uv, 0 );
		if ( !any( mask.ba ) ) return;

		float2 detailUv = i.Uv * DecalTileFactor;
		float4 detail = i.Sample( NormalBlood, detailUv );
		float3 stain = lerp( 1.0, BloodColor, saturate( mask.b / 0.225 ) );
		float wound = smoothstep( 0.85, 0.95, mask.a );
		o.Albedo = lerp( o.Albedo * stain, i.Sample( ColorBlood, detailUv ).rgb, wound );
		o.Metalness = lerp( o.Metalness, BloodMetalness, wound );
		o.Roughness = lerp( o.Roughness, detail.r, smoothstep( 0.5, 0.95, mask.a ) );
		float2 offset = ( 2 * mask.rg - 1 ) * smoothstep( 0, 0.1, mask.b );
		float3 stainedNormal = normalize( o.Normal + normalize( i.TangentU ) * offset.x - normalize( i.TangentV ) * offset.y );
		o.Normal = normalize( lerp( stainedNormal, i.NormalFromHemiOctahedron( detail.ag ), wound ) );
		if ( SelfIllum )
			o.Emission = lerp( o.Emission * stain, i.Sample( SelfIllumMaskBlood, detailUv ).rgb * BloodSelfIllumTint, wound );
	}
}
