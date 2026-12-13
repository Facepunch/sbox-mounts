import sbox.surface.v1;

public struct IceCoordinates
{
	public float3 Projection;
}

[VertexLayout( VertexLayout.Standard ), Translucent, DepthWrite, ShaderFlag( "translucent" ),
	ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct IceSurface : ISurface
{
	typealias Varyings = IceCoordinates;
	[Srgb] Texture2D ColorTranslucency;
	Texture2D NormalSpecularMask;
	[Srgb] TextureCube EnvironmentMap;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ClampSampler;
	float TexCoordScale = 1;
	float3 TexCoordOffset;
	float BumpStrength = 1;
	float FresnelBumpStrength = 1;
	float3 SpecularColor = 1;
	float SpecularScale = 1;
	float SpecularExponent = 1;
	float3 EnvironmentMapTint = 1;
	float EnvironmentMapBoost = 1;
	float3 InteriorLightTint = 1;
	float InteriorDirectLightScale = 1;
	float InteriorAmbientLightScale = 1;
	float3 InteriorRefractTint = 1;
	float InteriorRefractStrength;
	float InteriorRefractBlur;
	float3 InteriorMixParams = float3( 0, 1, 1 );

	public void Vertex( inout WorldVertexInput v, inout Varyings coords )
	{
		coords.Projection = v.Position * TexCoordScale - TexCoordOffset;
	}

	float3 ProjectionWeights( float3 normal )
	{
		float3 weights = max( abs( normal ) - 0.2, 0 );
		return weights / (weights.x + weights.y + weights.z);
	}

	float4 ProjectColor( SurfaceInput<Varyings> i, float3 w )
	{
		float3 uv = i.Varyings.Projection, dx = i.VaryingsDdx.Projection, dy = i.VaryingsDdy.Projection;
		return w.x * i.SampleGrad( ColorTranslucency, uv.yz, dx.yz, dy.yz )
			+ w.y * i.SampleGrad( ColorTranslucency, uv.zx, dx.zx, dy.zx )
			+ w.z * i.SampleGrad( ColorTranslucency, uv.xy, dx.xy, dy.xy );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		o.Albedo = ProjectColor( i, ProjectionWeights( i.Normal ) ).rgb;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float3 w = ProjectionWeights( i.Normal );
		float4 color = ProjectColor( i, w );
		float3 uv = i.Varyings.Projection, dx = i.VaryingsDdx.Projection, dy = i.VaryingsDdy.Projection;
		float4 x = i.SampleGrad( NormalSpecularMask, uv.yz, dx.yz, dy.yz );
		float4 y = i.SampleGrad( NormalSpecularMask, uv.zx, dx.zx, dy.zx );
		float4 z = i.SampleGrad( NormalSpecularMask, uv.xy, dx.xy, dy.xy );
		float3 nx = ComputeNormalFromRGTexture( x.ag ).zxy;
		float3 ny = ComputeNormalFromRGTexture( y.ag ).yzx;
		float3 nz = ComputeNormalFromRGTexture( z.ag );
		nx.x *= sign( i.Normal.x );
		ny.y *= sign( i.Normal.y );
		nz.z *= sign( i.Normal.z );
		float3 perturbation = w.x * nx + w.y * ny + w.z * nz;
		perturbation -= i.Normal * dot( perturbation, i.Normal );
		o.Normal = normalize( i.Normal + BumpStrength * perturbation );
		float3 fresnelNormal = normalize( i.Normal + FresnelBumpStrength * perturbation );
		float grazing = saturate( 1 - dot( i.View, fresnelNormal ) );
		float3 reflected = reflect( -i.View, o.Normal );
		float3 environment = i.Sample( EnvironmentMap, reflected ).rgb * EnvironmentMapTint * (EnvironmentMapBoost * grazing);

		float2 slope = (w.x * x.ag + w.y * y.ag + w.z * z.ag) * 2 - 1;
		float2 center = saturate( i.ScreenUv + slope * InteriorRefractStrength );
		static const float2 taps[8] = {
			float2( 0.3475, 0.0042 ), float2( 0.8806, 0.3430 ), float2( -0.0041, -0.6197 ), float2( 0.0472, 0.4964 ),
			float2( -0.3730, 0.0874 ), float2( -0.9217, -0.3177 ), float2( -0.6289, 0.7388 ), float2( 0.5744, -0.7741 )
		};
		float3 background = 0;
		for ( int k = 0; k < 8; ++k )
			background += Background.SampleLevel( ClampSampler, saturate( center + taps[k] * InteriorRefractBlur ) * i.FrameBufferUvScale, 0 ).rgb;

		SurfaceLight light = lighting.LightMaterial( o );
		float3 interior = InteriorLightTint * (InteriorAmbientLightScale * light.IndirectDiffuse + InteriorDirectLightScale * light.Diffuse);
		float mix = lerp( InteriorMixParams.x, InteriorMixParams.y, pow( grazing, InteriorMixParams.z ) );
		interior = lerp( background * (InteriorRefractTint * 0.125), interior, mix );
		float highlight = pow( saturate( dot( reflected, -i.SunDirection ) ), SpecularExponent );
		float mask = dot( w, float3( x.r, y.r, z.r ) );
		float3 exterior = (color.rgb + SpecularColor * (SpecularScale * highlight * mask)) * light.Diffuse;
		float3 result = lerp( interior + environment, exterior, color.a );
		if ( lighting.FogEnabled() ) result = lighting.VolumetricFog( lighting.Fog( result ) );
		return float4( result, 1 );
	}
};
