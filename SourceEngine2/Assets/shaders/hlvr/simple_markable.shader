import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" )]
public struct SimpleMarkable : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	[Attribute( "D_DRY_ERASE_MARKER" )] bool Marked;
	[Attribute( "$DryEraseMarker" )] Texture2D Marker;
	[Sampler( Filter.Anisotropic, Address.Clamp, 8 )] SamplerState MarkerSampler;
	[Attribute( "g_matWorldToMarkerTextureRow0" )] float4 MarkerRow0;
	[Attribute( "g_matWorldToMarkerTextureRow1" )] float4 MarkerRow1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		SurfaceInput primary = i;
		primary.UvDdx *= TexCoordScale;
		primary.UvDdy *= TexCoordScale;
		float4 color = primary.Sample( Color, uv );
		float3 normal = primary.Sample( Normal, uv ).rgb;
		o.Albedo = color.rgb * SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		o.Metalness = color.a;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.AmbientOcclusion = primary.Sample( AmbientOcclusion, uv ).r;
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		o = lighting.ApplyDecals( o );
		SurfaceLight lit = lighting.LightMaterialWithSpecular( o, lerp( 0.04, o.Albedo, o.Metalness ) );
		float3 ink = 1;
		if ( Marked )
		{
			float4 position = float4( i.Position, 1 );
			float2 uv = float2( dot( MarkerRow0, position ), dot( MarkerRow1, position ) );
			ink = pow( Marker.Sample( MarkerSampler, uv ).rgb, rcp( max( 0.01, dot( i.View, o.Normal ) ) ) );
			lit.Specular *= ink;
			lit.IndirectSpecular *= ink;
		}

		float3 color = lit.Color( o ) * ink;
		if ( FogEnabled && lighting.FogEnabled() ) color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
}
