import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct StandardLit : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;
	Texture2D ScrollSpeed;
	[Srgb] TextureCube EnvironmentMapCube;
	[Srgb] Texture2D EnvironmentMapColor;
	[Srgb] Texture2D RimLightColor;
	Texture2D RimLightFalloff;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState FalloffSampler;
	[Feature] bool EnvironmentMap;
	[Feature, ParameterKey( "Rimlight" )] bool RimLight;
	[Feature, Range( 0, 2 )] int ScrollUv;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Color] float3 ColorTint = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 ScrollUvDirection = float2( 0, 1 );
	float ScrollUvSpeed = 1;
	float SpecularIntensity = 1;
	float SelfIllumScale = 1;
	float EnvironmentMapScale = 1;
	float RimLightSourceScale = 2;
	float BumpStrength = 1;
	float AlphaTestReference = 0.7;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float2 albedoUv = uv;
		if ( ScrollUv != 0 )
		{
			albedoUv += i.Sample( ScrollSpeed, uv ).g * ScrollUvDirection * ( ScrollUvSpeed * i.Time );
			if ( ScrollUv == 2 ) uv = albedoUv;
		}
		float4 color = i.Sample( Color, albedoUv );
		float3 normalTs = ComputeNormalFromRGTexture( i.Sample( Normal, uv ).ag );
		normalTs.xy *= BumpStrength;
		o.Normal = TransformNormal( normalize( normalTs ), i.Normal, i.TangentU, i.TangentV );
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb;
		float4 masks = i.Sample( Specular, uv );
		o.SpecularScale = masks.r * SpecularIntensity;
		o.Emission = o.Albedo * masks.g * SelfIllumScale;
		if ( EnvironmentMap )
			o.Emission += i.Sample( EnvironmentMapCube, reflect( -i.View, o.Normal ) ).rgb * i.Sample( EnvironmentMapColor, uv ).rgb * EnvironmentMapScale;
		if ( RimLight )
		{
			float facing = saturate( dot( i.View, o.Normal ) );
			float rim = i.SampleLevel( RimLightFalloff, float2( facing, 0.5 ), 0, FalloffSampler ).r;
			o.Emission += rim * i.Sample( RimLightColor, uv ).rgb * RimLightSourceScale;
		}
		o.Opacity = AlphaTest || Translucent ? color.a : 1;
		o.AlphaTestReference = AlphaTestReference;
	}
}
