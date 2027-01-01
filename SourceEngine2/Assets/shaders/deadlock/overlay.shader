import sbox.surface.v1;
#include "lightmap.slangh"

[VertexLayout( VertexLayout.Common ), Translucent, Blend( BlendMode.Alpha ), NoDepthWrite, DepthBias( 250, 0.5 ),
	ShaderFlag( "overlay" ), ShaderFlag( "DoNotCastShadows" ), ShaderFlag( "NeedsLightProbe" ), ShaderFlag( "SupportsLightmapping" )]
public struct Overlay : ISurface
{
	typealias Varyings = WorldVaryings;

	[Srgb, Opacity] Texture2D Color;
	Texture2D NormalRoughness;
	Texture2D SelfIllumTintMask;
	[Color] float3 ColorTint = 1;
	[Color] float3 SelfIllumTint = 1;
	float SelfIllumAlbedoFactor = 1;
	float SelfIllumScale;
	float2 AlbedoScrollSpeed;
	float2 AlbedoTexcoordUVOffset;
	float2 NormalAndRoughnessScrollSpeed;
	float2 NormalAndRoughnessTexcoordUVOffset;
	float2 SelfIllumScrollSpeed;
	float2 SelfIllumTexcoordOffset;
	float2 ColorTranslucencyInputRange = float2( 0, 1 );
	float2 ColorTranslucencyOutputRange = float2( 0, 1 );
	float2 NormalTranslucencyInputRange = float2( 0, 1 );
	float2 NormalTranslucencyOutputRange = float2( 0, 1 );
	float2 RoughnessSelfIllumAoTranslucencyInputRange = float2( 0, 1 );
	float2 RoughnessSelfIllumAoTranslucencyOutputRange = float2( 0, 1 );

	// An overlay fades its color, normal and surface apart from each other.
	static float Remap( float value, float2 input, float2 output )
	{
		return lerp( output.x, output.y, saturate( ( value - input.x ) / max( input.y - input.x, 0.0001 ) ) );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.Paint.rgb = EnvironmentPaint( values );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return ShadeWorld( i, lighting, o );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv + AlbedoTexcoordUVOffset + frac( AlbedoScrollSpeed * i.Time ) );
		float3 normal = i.Sample( NormalRoughness, i.Uv + NormalAndRoughnessTexcoordUVOffset + frac( NormalAndRoughnessScrollSpeed * i.Time ) ).rgb;
		float2 masks = i.Sample( SelfIllumTintMask, i.Uv + SelfIllumTexcoordOffset + frac( SelfIllumScrollSpeed * i.Time ) ).rg;
		float opacity = color.a * i.VertexTint.a;
		o.Opacity = Remap( opacity, ColorTranslucencyInputRange, ColorTranslucencyOutputRange );
		float normalOpacity = Remap( opacity, NormalTranslucencyInputRange, NormalTranslucencyOutputRange );
		float surfaceOpacity = Remap( opacity, RoughnessSelfIllumAoTranslucencyInputRange, RoughnessSelfIllumAoTranslucencyOutputRange );
		o.Albedo = color.rgb * lerp( 1.0, SrgbGammaToLinear( ColorTint ) * i.VertexTint.rgb, masks.g );
		o.Normal = normalize( lerp( i.Normal, i.NormalFromHemiOctahedron( normal.rg ), normalOpacity ) );
		o.Roughness = lerp( 1.0, normal.b, surfaceOpacity );
		float3 glow = SrgbGammaToLinear( SelfIllumTint ) * lerp( 1.0, o.Albedo, SelfIllumAlbedoFactor );
		o.Albedo = lerp( o.Albedo, glow, masks.r * saturate( SelfIllumScale ) );
		o.Emission = o.Albedo * ( masks.r * SelfIllumScale * surfaceOpacity );
	}
}
