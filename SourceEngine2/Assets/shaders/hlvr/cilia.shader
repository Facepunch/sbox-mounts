import sbox.surface.v1;

public struct CiliaVaryings
{
	public float3 Glow;
	public float3 Center : TEXCOORD6;
}

[VertexLayout( VertexLayout.Common ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "AnimatesVertices" )]
public struct Cilia : ISurface
{
	typealias Varyings = CiliaVaryings;

	[Srgb] Texture2D ColorA;
	Texture2D NormalA;
	float MetalnessA;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	float FadeExponent = 1;
	float3 XenGlowColor = float3( 0.1, 0.2, 0.5 );
	float XenGlowPower = 0.2;
	float XenTipFalloff = 8;
	float XenTipStrength = 3;
	[Attribute( "D_XEN_EXCITED" )] bool g_bXenExcited = false;
	[Attribute( "XenExcitation" )] float g_flXenExcitation = 0;
	[Attribute( "XenDepression" )] float g_flXenDepression = 0;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout CiliaVaryings output )
	{
		float3 p = v.Position + v.Normal * 4;
		float t = v.Time;
		float tip = 1 - v.Uv.y;
		float tipSquared = tip * tip;
		float sharedPhase = dot( p, float3( 0.052, 0.1, 0.2 ) ) + 5 * v.Uv.y;

		float3 slowPhase = float3( p.z * 0.02 + p.x * 0.2, p.x * 0.12 + p.y * 0.1, p.y * 0.5 + p.z * 0.15 );
		float3 slowDetail = float3( p.y * 0.1 + p.x * 0.03, p.x * 0.052 + p.y * 0.02, p.z * 0.022 );
		float3 slow = sin( slowPhase + t * float3( 1, 0.3, 0.2 ) )
			+ 1.5 * sin( slowDetail + t * float3( 0.2, 1.3, 0.1 ) ) + sin( sharedPhase + 2.2 * t );

		float3 fastPhase = float3( p.y * 0.02 + p.x * 0.2, p.z * 0.12 + p.y * 0.1, p.x * 0.32 + p.z * 0.1 );
		float3 fastDetail = float3( slowDetail.x, p.z * 0.052 + p.y * 0.02, p.x * 0.2 + p.z * 0.1 );
		float3 fast = sin( fastPhase + t * float3( 8, 7, 4 ) )
			+ 1.5 * sin( fastDetail + t * float3( 5, 6, 3 ) ) + sin( sharedPhase + 19.8 * t );

		float3 offset = slow * float3( 1, 1, 0.5 ) * tipSquared + fast * ( 0.25 * tip );
		float glowPower;
		if ( g_bXenExcited )
		{
			float3 center = v.ObjectOrigin + output.Center;
			float3 radial = v.Position - center;
			float excitation = smoothstep( 0, 0.98, saturate( g_flXenExcitation ) * ( 1 + frac( center.x + center.y ) ) - 0.01 );
			float beat = sin( 20 * t + 16 * tipSquared );
			float3 detail = float3( fastDetail.xy, p.x * 0.2 + p.z * 0.4 );
			float3 tremor = sin( fastPhase + t * float3( 44, 27, 30 ) )
				+ 1.5 * sin( detail + t * float3( 28, 30, 45 ) ) + sin( sharedPhase + 41.8 * t );
			float3 extended = lerp( -0.15 * radial, 0.55 * radial - 2 * v.Normal, tipSquared );
			offset = lerp( offset, radial * lerp( 0.15, -0.25, tipSquared ), saturate( g_flXenDepression ) );
			offset = lerp( offset, extended * ( 1 - 0.01 * beat ) + tremor * ( 0.03 * tip ), excitation );
			glowPower = excitation * pow( tipSquared, 8 ) * ( 1 + 0.3 * beat );
		}
		else
		{
			glowPower = 0.5 * tipSquared * ( 0.8 + 0.5 * sin( 2 * t + 16 * tipSquared ) );
		}
		v.Position += offset;

		float tipGlow = XenTipStrength * saturate( 1 - length( offset ) * 0.25 ) * pow( tipSquared, XenTipFalloff );
		output.Glow = XenGlowColor * ( tipGlow + XenGlowPower * glowPower );
	}

	public void Evaluate( SurfaceInput<CiliaVaryings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset + i.Time * TexCoordScrollSpeed;
		float2 dx = i.UvDdx * TexCoordScale, dy = i.UvDdy * TexCoordScale;
		float4 color = i.SampleGrad( ColorA, uv, dx, dy );
		float4 normal = i.SampleGrad( NormalA, uv, dx, dy );
		o.Albedo = color.rgb;
		o.AmbientOcclusion = color.a;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = MetalnessA;
		o.Emission = i.Varyings.Glow;
		o.Opacity = pow( i.VertexTint.a, FadeExponent );
		o.Fog = FogEnabled;
	}
}
