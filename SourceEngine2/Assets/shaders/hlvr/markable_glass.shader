import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Translucent, NoDepthWrite, ShaderFlag( "translucent" ),
	Blend( BlendMode.Premultiplied ), ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct MarkableGlass : ISurface
{
	[Srgb] Texture2D GlassDust;
	[Srgb] Texture2D GlassBackfaceDust;
	[Srgb] Texture2D GlassTintColor;
	Texture2D Normal;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool DoNotCastShadows;
	[Feature] bool CheapDullGlass;
	float ShadowSoftness = 1;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float Thickness = 1;
	float DustForwardScattering = 0.5;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		float facing = max( dot( i.View, i.Normal ), 0.0001 );
		float3 dx = ddx( i.Position ), dy = ddy( i.Position );
		float2 du = ddx( uv ), dv = ddy( uv );
		float2 tx = float2( dot( dx, i.TangentU ), dot( dy, i.TangentU ) );
		float2 ty = float2( dot( dx, i.TangentV ), dot( dy, i.TangentV ) );
		float u = abs( tx.x ) > abs( tx.y ) ? du.x / tx.x : dv.x / tx.y;
		float v = abs( ty.x ) > abs( ty.y ) ? du.y / ty.x : dv.y / ty.y;
		float2 farUv = uv - Thickness / facing * float2(
			dot( i.View, i.TangentU ) * ( max( abs( tx.x ), abs( tx.y ) ) > 0.00001 ? u : 0 ),
			dot( i.View, i.TangentV ) * ( max( abs( ty.x ), abs( ty.y ) ) > 0.00001 ? v : 0 ) );

		float2 frontUv = i.FrontFace ? uv : farUv;
		float2 backUv = i.FrontFace ? farUv : uv;
		float4 front = i.Sample( GlassDust, frontUv );
		float4 back = i.Sample( GlassBackfaceDust, backUv );
		float4 nearDust = i.FrontFace ? front : back;
		float4 farDust = i.FrontFace ? back : front;
		float3 tint = i.Sample( GlassTintColor, uv ).rgb;
		float3 packed = i.Sample( Normal, i.Uv ).rgb;
		o.Normal = i.NormalFromHemiOctahedron( packed.rg );
		o.Roughness = packed.b;
		o.Specular = !CheapDullGlass;
		o.ScreenReflections = false;

		float nearTransmission = 1, farTransmission = 1;
		if ( !CheapDullGlass )
		{
			// Each deposit shadows the opposite face at the projected UV of that deposit.
			float frontMip = max( ShadowSoftness, GlassDust.Get().CalculateLevelOfDetail( g_MaterialFiltering, backUv ) );
			float backMip = max( ShadowSoftness, GlassBackfaceDust.Get().CalculateLevelOfDetail( g_MaterialFiltering, frontUv ) );
			float frontClear = 1 - GlassDust.Get().SampleLevel( g_MaterialFiltering, backUv, frontMip ).a;
			float backClear = 1 - GlassBackfaceDust.Get().SampleLevel( g_MaterialFiltering, frontUv, backMip ).a;
			nearTransmission = i.FrontFace ? backClear : frontClear;
			farTransmission = i.FrontFace ? frontClear : backClear;
		}

		float3 through = pow( tint, rsqrt( 1 - (4.0 / 9.0) * (1 - facing * facing) ) ) * (1 - nearDust.a);
		float3 scatterTint = pow( tint, 1.6 );
		o.Albedo = nearDust.rgb * nearDust.a * (1 - DustForwardScattering)
			+ through * farDust.rgb * farDust.a * scatterTint * farTransmission * (1 - DustForwardScattering);
		o.Transmission = (nearDust.rgb * nearDust.a * scatterTint * nearTransmission + through * farDust.rgb * farDust.a) * DustForwardScattering;
		o.BackfaceTransmission = true;
		o.Opacity = 1 - dot( through * (1 - farDust.a), float3( 0.2125, 0.7154, 0.0721 ) );
	}
}
