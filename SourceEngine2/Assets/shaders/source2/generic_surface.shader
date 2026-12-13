import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct GenericSurface : ISurface
{
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState g_GenericDefault;
	[Opacity] Texture2D Color;
	Texture2D TintMask;
	Texture2D Normal;
	Texture2D Roughness;
	Texture2D MetalnessReflectanceFresnel;
	Texture2D SelfIllumMask;

	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature] bool Specular;
	[Feature] bool SelfIllum;
	[Feature] bool Unlit;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, TwoSided] bool RenderBackfaces;

	[Color] float3 ColorTint = 1;
	float BumpStrength = 1;
	float2 GlossinessRange = float2( 0, 1 );
	float2 MetalnessRange = float2( 0, 1 );
	float OpacityScale = 1;
	float AlphaTestReference = 0.5;
	float SelfIllumScale = 1;
	[Color] float3 SelfIllumTint = 1;
	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv, g_GenericDefault );
		float3 albedo = color.rgb;

		float tintMask = UseTintMask ? i.Sample( TintMask, i.Uv, g_GenericDefault ).g : 1.0;
		albedo = lerp( albedo, albedo * ColorTint * i.VertexTint.rgb, tintMask );

		if ( !Unlit )
		{
			// Generic DXT5 normals store X in alpha and Y in green. Compensate for the combiner's Y flip.
			float3 normalTs = ComputeNormalFromRGTexture( i.Sample( Normal, i.Uv, g_GenericDefault ).ag );
			normalTs.y = -normalTs.y;
			normalTs.xy *= BumpStrength;
			o.Normal = TransformNormal( normalize( normalTs ), i.Normal, i.TangentU, i.TangentV );
		}

		o.Roughness = 0;
		o.Metalness = 0;
		o.SpecularScale = 0;
		if ( Specular )
		{
			float4 rough = i.Sample( Roughness, i.Uv, g_GenericDefault );
			float2 scaleBias = float2( max( 1.0 - GlossinessRange.x, 1.0 - GlossinessRange.y ) - ( 1.0 - GlossinessRange.y ), 1.0 - GlossinessRange.y );
			o.Roughness = min( 1.0, ( rough.b + rough.a ) * 0.5 * scaleBias.x + scaleBias.y + ( rough.r + rough.g ) * 0.5 );
			float metalness = i.Sample( MetalnessReflectanceFresnel, i.Uv, g_GenericDefault ).r;
			o.Metalness = metalness * ( max( MetalnessRange.x, MetalnessRange.y ) - MetalnessRange.x ) + MetalnessRange.x;
			o.SpecularScale = 1;
		}
		else
		{
			o.Specular = false;
		}

		// Generic alpha testing uses a hard coverage cut at the material cutoff.
		o.Opacity = i.VertexTint.a;
		if ( Translucent ) o.Opacity *= color.a * OpacityScale;
		if ( AlphaTest ) o.Coverage = color.a < AlphaTestReference ? 0.0 : 1.0;
		o.Additive = AdditiveBlend;
		o.Fog = FogEnabled;

		// Self-illumination: the albedo lit by the mask (green), taken off the diffuse and specular colours there
		if ( SelfIllum )
		{
			float mask = i.Sample( SelfIllumMask, i.Uv, g_GenericDefault ).g;
			o.Emission = SelfIllumScale * SelfIllumTint * albedo * mask;
			o.DiffuseScale = 1.0 - mask;
			o.SpecularScale *= 1.0 - mask;
		}

		o.Unlit = Unlit;
		o.Albedo = albedo;
	}
}
