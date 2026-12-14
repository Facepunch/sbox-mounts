import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), Translucent, NoDepthWrite, Blend( BlendMode.Premultiplied ),
	ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" )]
public struct ReflectiveGlass : ISurface
{
	[Feature] bool BaseTexture;
	[Feature] bool NormalMap;
	[Feature] bool Cubemap;
	[Srgb] Texture2D Base;
	Texture2D Normal;
	Texture2D GlossReflectance;
	[Srgb] TextureCube CubeMap;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float3 BaseTint = 1;
	float BaseOpacityScale = 1;
	float ReflectBumpStrength = 1;
	float CubeMapScalar = 1;
	float FresnelReflectance;
	float FresnelExponent = 5;
	float GlossScalar = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		o.Normal = i.Normal;
		if ( NormalMap )
		{
			float3 n = ComputeNormalFromRGTexture( i.Sample( Normal, uv ).ag );
			n.xy *= ReflectBumpStrength;
			o.Normal = TransformNormal( normalize( n ), i.Normal, i.TangentU, i.TangentV );
		}

		float2 masks = i.Sample( GlossReflectance, uv ).rg;
		o.Roughness = 1 - saturate( masks.r * GlossScalar );
		float facing = saturate( dot( o.Normal, i.View ) );
		float reflectance = masks.g * lerp( FresnelReflectance, 1.0, pow( 1 - facing, FresnelExponent ) );
		if ( Cubemap )
			o.Emission = i.Sample( CubeMap, reflect( -i.View, o.Normal ) ).rgb * (CubeMapScalar * reflectance);

		// Clear glass has only the reflection. The river also has a tinted base layer.
		float4 baseColor = BaseTexture ? i.Sample( Base, uv ) : 0;
		float opacity = saturate( baseColor.a * BaseOpacityScale );
		o.Albedo = baseColor.rgb * SrgbGammaToLinear( BaseTint ) * opacity;
		o.Opacity = lerp( opacity, 1.0, reflectance );
	}
}
