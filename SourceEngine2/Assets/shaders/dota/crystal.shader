import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), Translucent, TwoSided, Blend( BlendMode.Alpha ),
	ShaderFlag( "translucent" ), ShaderFlag( "renderbackfaces" ), ShaderFlag( "NeedsLightProbe" )]
public struct Crystal : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	[Srgb] TextureCube CubeMapExterior;
	[Srgb] TextureCube CubeMapInterior;
	[Feature] bool NormalMap;
	[Feature] bool SpecularCubeMap;
	[Feature] bool SeparateInteriorCubeMap;
	float3 ColorTint = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float BumpStrength = 1;
	float CubeMapScalarExterior = 1;
	float CubeMapScalarInterior = 1;
	float FresnelExponent = 5;
	float FresnelReflectance;
	float SpecularIntensity = 1;
	float OpacityScale = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float4 color = i.Sample( Color, uv );
		o.Albedo = color.rgb * ColorTint * ColorTint * i.VertexTint.rgb;
		if ( NormalMap )
		{
			float3 n = ComputeNormalFromRGTexture( i.Sample( Normal, uv ).ag );
			n.xy *= BumpStrength;
			o.Normal = TransformNormal( normalize( n ), i.Normal, i.TangentU, i.TangentV );
		}

		float grazing = pow( 1 - saturate( dot( i.View, o.Normal ) ), FresnelExponent );
		float fresnel = lerp( FresnelReflectance, 1, grazing ) * i.VertexTint.a;
		o.SpecularScale = SpecularIntensity * fresnel;
		if ( SpecularCubeMap )
		{
			float3 direction = reflect( -i.View, o.Normal );
			float3 cube = !i.FrontFace && SeparateInteriorCubeMap
				? i.Sample( CubeMapInterior, direction ).rgb : i.Sample( CubeMapExterior, direction ).rgb;
			o.Emission = cube * (i.FrontFace ? CubeMapScalarExterior : CubeMapScalarInterior) * fresnel;
		}
		o.Opacity = i.FrontFace ? color.a * OpacityScale : 1;
	}
};
