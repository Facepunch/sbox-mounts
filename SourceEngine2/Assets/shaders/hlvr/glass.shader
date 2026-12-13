import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Translucent, NoDepthWrite, Blend( BlendMode.Premultiplied ),
	ShaderFlag( "translucent" ), ShaderFlag( "bWantsFBCopyTexture" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" ), ShaderFlagOf( "renderbackfaces", "RenderBackfaces" )]
public struct Glass : ISurface
{
	[Srgb, Opacity] Texture2D Color;
	[Srgb] Texture2D TintColor;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState ScreenSampler;
	[Feature] bool DoNotCastShadows;
	[Feature, TwoSided] bool RenderBackfaces;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	float OpacityScale = 1;
	float Metalness;
	float EdgeColorFalloff = 3;
	float EdgeColorThickness = 0.1;
	float EdgeColorMaxOpacity = 0.5;
	[Color] float3 EdgeColor;
	float EmissiveEdgeColorFalloff = 3;
	float EmissiveEdgeColorThickness = 0.1;
	[Color] float3 EmissiveColor;
	[Color] float3 EmissiveEdgeColor;
	float EmissiveStrength = 0.5;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float4 color = i.Sample( Color, uv );
		float3 normal = i.Sample( Normal, uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;

		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1.0, i.VertexTint.rgb, ModelTintAmount );
		float fade = pow( i.VertexTint.a, FadeExponent );
		float opacity = saturate( color.a * OpacityScale * fade );
		float facing = dot( i.View, o.Normal );
		float edge = pow( saturate( 1 - facing + EdgeColorThickness ), EdgeColorFalloff );
		float3 transmission = i.Sample( TintColor, uv ).rgb * ( 1 - opacity );
		transmission *= lerp( 1.0, EdgeColor, edge * EdgeColorMaxOpacity * ( 1 - opacity ) );
		transmission = lerp( 1.0, transmission, fade );
		float common = min( transmission.x, min( transmission.y, transmission.z ) );
		o.Opacity = 1 - common;
		o.Albedo = color.rgb * tint * opacity * fade;
		float emissiveEdge = pow( saturate( 1 - facing + EmissiveEdgeColorThickness ), EmissiveEdgeColorFalloff );
		o.Emission = lerp( EmissiveColor, EmissiveEdgeColor, emissiveEdge ) * EmissiveStrength * fade;
		if ( any( transmission > common ) )
			o.Emission += Background.SampleLevel( ScreenSampler, i.ScreenUv * i.FrameBufferUvScale, 0 ).rgb * ( transmission - common );
	}
}
