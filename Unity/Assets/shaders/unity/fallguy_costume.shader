import sbox.surface.v1;

public struct CostumeVaryings
{
	public float4 Color : COLOR0;
}

[Stream( Stream.Color )]
public struct FallGuyCostume : ISurface
{
	typealias Varyings = CostumeVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;
	bool UseMetallicRoughness;
	bool UseScrollingTex;
	bool InvertRoughness;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D MetallicRoughness;
	Texture2D OcclusionMap;
	[Srgb] Texture2D Emission;
	[Srgb] Texture2D ScrollingTex;

	float4 TexCoordTransform = float4( 1, 1, 0, 0 );
	float4 MainColor = 1;
	float4 TeamColor = 1;

	float NormalStrength = 1;
	float OcclusionStrength = 0;

	float Metalness = 0;
	float Roughness = 0.5;
	float RoughnessRange = 1;
	float AlphaTestReference = 0.5;

	float3 EmissionColor = 0;
	float EmissivePower = 3;
	float EmissionMin = 1;
	float EmissionMax = 1;

	float3 RimColor = 0;
	float RimPower = 3;

	float2 ScrollSpeed = float2( 0, 0 );

	float3 SampleNormal( SurfaceInput<Varyings> i, float2 uv )
	{
		float4 packed = i.Sample( Normal, uv );
		return ComputeNormalFromRGTexture( float2( packed.r * packed.a, packed.g ) );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordTransform.xy + TexCoordTransform.zw;

		float4 baseTex = i.Sample( Color, uv ) * MainColor * TeamColor;
		if ( Unlit )
			baseTex *= i.Varyings.Color;

		if ( UseScrollingTex )
		{
			float2 scrollUv = uv + i.Time * ScrollSpeed;
			float4 scrollSample = i.Sample( ScrollingTex, scrollUv );
			baseTex.rgb += scrollSample.rgb * scrollSample.a;
		}

		float metal = Metalness;
		float rough = Roughness;

		if ( UseMetallicRoughness )
		{
			float4 mr = i.Sample( MetallicRoughness, uv );
			metal = mr.r;
			rough = InvertRoughness ? (1.0 - mr.g) : mr.g;
		}

		rough = saturate( rough * RoughnessRange );

		float3 normalWs = i.Normal;
		if ( NormalStrength != 0 )
		{
			float3 strength = float3( NormalStrength, NormalStrength, 1 );
			normalWs = i.ToWorld( SampleNormal( i, uv ) * strength );
		}

		float ao = 1.0;
		if ( OcclusionStrength != 0 )
			ao = lerp( 1.0, i.Sample( OcclusionMap, uv ).g, OcclusionStrength );

		float3 emissive = i.Sample( Emission, uv ).rgb * EmissionColor * EmissivePower;
		if ( EmissionMax > EmissionMin )
			emissive = clamp( emissive, EmissionMin, EmissionMax );

		float3 viewDir = normalize( i.View );
		float ndotv = saturate( dot( normalize( normalWs ), viewDir ) );
		float rim = pow( saturate( 1.0 - ndotv ), max( RimPower, 0.001 ) );
		float3 rimContrib = RimColor * rim;

		o.Albedo = saturate( baseTex.rgb + rimContrib );
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent || Additive ? baseTex.a : 1);
		o.AlphaTestReference = AlphaTestReference;
		o.Metalness = Unlit ? 0 : saturate( metal );
		o.Roughness = rough;
		o.AmbientOcclusion = ao;
		o.Emission = emissive;
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
