import sbox.surface.v1;

[Translucent, Blend( BlendMode.Premultiplied ), NoDepthWrite]
public struct VolumeClouds : ISurface
{
	[Feature, TwoSided] bool RenderBackfaces;
	[ParameterKey( "Color" ), Srgb, Input( Inputs.SourceColor, "Source 1", 0, 0 ), InputSpace( Inputs.SourceColor, ColorSpace.Srgb ),
	 Suffix( Inputs.SourceColor, "_color" ), InputDefault( Inputs.SourceColor, 0, 0, 0, 0 ), Pack( TextureFormat.DXT5 ), Channel( Mask.RGBA, Inputs.SourceColor )] Texture2D Color;
	[ParameterKey( "Texture2" ), Srgb, Input( Inputs.SourceTexture2, "Source 1", 0, 0 ), InputSpace( Inputs.SourceTexture2, ColorSpace.Srgb ),
	 Suffix( Inputs.SourceTexture2, "_color" ), InputDefault( Inputs.SourceTexture2, 0, 0, 0, 0 ), Pack( TextureFormat.DXT5 ), Channel( Mask.RGBA, Inputs.SourceTexture2 )] Texture2D Texture2;
	[ParameterKey( "Texture3" ), Srgb, Input( Inputs.SourceTexture3, "Source 1", 0, 0 ), InputSpace( Inputs.SourceTexture3, ColorSpace.Srgb ),
	 Suffix( Inputs.SourceTexture3, "_color" ), InputDefault( Inputs.SourceTexture3, 0, 0, 0, 0 ), Pack( TextureFormat.DXT5 ), Channel( Mask.RGBA, Inputs.SourceTexture3 )] Texture2D Texture3;
	[Sampler( Filter.Anisotropic, Address.Clamp )] SamplerState CloudFilter;
	float3 SourceCloudSpeed = float3( 4, 2, 1 );
	float SourceEffectTime;
	float SourceEffectRuntime = 1;

	// The parallax step and the texture rotate about the same axis.
	static float4 CloudRay( float2 uv, float2 step, float angle )
	{
		float sine, cosine;
		sincos( angle, sine, cosine );
		float2x2 rotation = float2x2( cosine, -sine, sine, cosine );
		return float4( mul( rotation, uv - 0.5 ) + 0.5, mul( rotation, step ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 step = -0.005 * float2( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ) );
		float3 angles = 0.065 * lerp( SourceEffectTime, i.Time, SourceEffectRuntime ) * SourceCloudSpeed;
		float4 a = CloudRay( i.Uv, step, angles.x );
		float4 b = CloudRay( i.Uv, step, angles.y );
		float4 c = CloudRay( i.Uv, step, angles.z );
		float3 color = 0;
		float transparency = 1;
		[unroll] for ( int layer = 9; layer >= 0; --layer )
		{
			float4 inner = i.Sample( Color, saturate( a.xy + layer * a.zw ), CloudFilter );
			float4 middle = i.Sample( Texture2, saturate( b.xy + layer * b.zw ), CloudFilter );
			float4 outer = i.Sample( Texture3, saturate( c.xy + layer * c.zw ), CloudFilter );
			float opacity = 1 - (1 - inner.a) * (1 - middle.a) * (1 - outer.a);
			float blend = saturate( pow( opacity, lerp( 5, 0.8625, layer / 9.0 ) ) );
			color = inner.rgb * inner.a + middle.rgb * middle.a + outer.rgb * outer.a + color * (1 - blend);
			transparency *= 1 - blend;
		}
		o.Albedo = 0;
		o.Emission = color;
		o.Opacity = 1 - transparency;
		o.Unlit = true;
		o.Fog = false;
	}
}
