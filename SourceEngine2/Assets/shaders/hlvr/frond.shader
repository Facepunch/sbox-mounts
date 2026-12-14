import sbox.surface.v1;
#include "sbox/shading.slangh"

public struct FrondVaryings
{
	public float2 PrimaryUv;
	public float4 UvWind;
}

[VertexLayout( VertexLayout.Common ), ShaderFlag( "AnimatesVertices" ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Frond : ISurface
{
	typealias Varyings = FrondVaryings;
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TransmissiveColor;
	Texture2D UvMotionMask;
	[Feature, Range( 0, 4 )] int FoliageAnimation;
	[Feature, ParameterKey( "FoliageUvAnimation" )] bool AnimateUv;
	float FoliageUvAnimation;
	float SpatialIncoherence;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool TransmissiveBackfaceNdotl;
	[Feature] bool DoNotCastShadows;
	float FrondDeflectionStart;
	float FrondDeflectionEnd = 1;
	float FrondSpatialIncoherence;
	float FrondFlutter;
	bool FrondAnimationNormalFacing;
	bool UseObjectPivot;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float2 TexCoordScrollSpeed;
	[Color] float3 ColorTint = 1;
	float ModelTintAmount = 1;
	float FadeExponent = 1;
	float Metalness;
	float AmbientOcclusionDirectDiffuse;
	float AmbientOcclusionDirectSpecular;
	float AlphaTestReference = 0.5;
	float AntiAliasedEdgeStrength = 1;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		values.PrimaryUv = v.Uv * TexCoordScale + TexCoordOffset + v.Time * TexCoordScrollSpeed;
		values.UvWind = 0;
		if ( AnimateUv )
		{
			float2 phase = v.Time + v.ObjectPosition.xy * SpatialIncoherence;
			float4 wave = phase.xxyy * float4( 1, 9, 1, 8 );
			values.UvWind = ( sin( wave * 1.42 ) + sin( wave * 3.2 ) ) * ( 0.5 * length( v.Wind ) );
		}
		if ( FoliageAnimation != 4 ) return;

		float weight = saturate( ( abs( v.ObjectPosition.z ) - FrondDeflectionStart ) / max( FrondDeflectionEnd, 0.00001 ) );
		if ( weight == 0 || !any( v.Wind ) ) return;

		float3 bitangent = cross( v.ObjectNormal, v.ObjectTangent.xyz ) * v.ObjectTangent.w;
		float3x3 localFrame = float3x3( v.ObjectTangent.xyz, bitangent, v.ObjectNormal );
		float3x3 worldFrame = float3x3( v.TangentU, v.TangentV, v.Normal );
		float3x3 toWorld = mul( transpose( worldFrame ), localFrame );
		float scale = length( v.Position - v.ObjectOrigin ) / max( length( v.ObjectPosition ), 0.00001 );
		float3 direction = normalize( mul( transpose( toWorld ), g_vWindDirection.xyz ) * scale + float3( 0, 0.0001, 0 ) );
		if ( FrondAnimationNormalFacing ) weight *= 1 - abs( dot( v.ObjectNormal, direction ) );

		float t = v.Time + 0.5 * ( v.Position.x + v.Position.y ) * FrondSpatialIncoherence;
		float sway = 0.5 * ( sin( 2.13 * t ) + sin( 4.8 * t ) ) * length( v.Wind );
		float3 pivot = UseObjectPivot ? 0 : float3( v.ObjectPosition.xy, 0 );
		float phase = UseObjectPivot ? 0 : frac( pivot.x + pivot.y );
		float3 arm = v.ObjectPosition - pivot + direction * sway * weight;
		float flutterTime = ( v.Time + phase - sqrt( max( 1, length( arm ) * 0.001 ) ) ) * ( 12 + phase );
		float flutter = 0.5 * ( sin( 0.71 * flutterTime ) + sin( 1.6 * flutterTime ) );
		float sine, cosine;
		sincos( weight * FrondFlutter * sway * flutter, sine, cosine );
		float4 rotation = float4( cross( direction, float3( 0, 0, 1 ) ) * sine, cosine );
		float3 bent = pivot + QuaternionRotation( arm, rotation );
		v.Position += mul( toWorld, bent - v.ObjectPosition ) * scale;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Varyings.PrimaryUv;
		if ( AnimateUv )
		{
			float4 mask = i.Sample( UvMotionMask, uv );
			float4 wind = i.Varyings.UvWind;
			float2 sway = wind.xz + wind.yw * ( mask.a * 0.2 );
			float2 offset = lerp( sway, sway.yx, mask.r ) * ( ( 2 * mask.g - 1 ) * FoliageUvAnimation );
			uv += offset * float2( 1, 0.1 + mask.b );
		}
		float4 color = i.Sample( Color, uv );
		float3 tint = SrgbGammaToLinear( ColorTint ) * lerp( 1, i.VertexTint.rgb, ModelTintAmount );
		float3 normal = i.Sample( Normal, uv ).rgb;
		o.Albedo = color.rgb * tint;
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, uv ).r;
		o.AmbientOcclusionDirectDiffuse = AmbientOcclusionDirectDiffuse;
		o.AmbientOcclusionDirectSpecular = AmbientOcclusionDirectSpecular;
		o.BackfaceTransmission = TransmissiveBackfaceNdotl;
		if ( TransmissiveBackfaceNdotl ) o.Transmission = i.Sample( TransmissiveColor, uv ).rgb * tint;
		o.Opacity = pow( i.VertexTint.a, FadeExponent ) * ( AlphaTest ? color.a : 1 );
		o.AlphaTestReference = AlphaTestReference;
		o.AntiAliasedEdgeStrength = AntiAliasedEdgeStrength;
		o.OpacityUvScale = TexCoordScale;
		o.Fog = FogEnabled;
	}
}
