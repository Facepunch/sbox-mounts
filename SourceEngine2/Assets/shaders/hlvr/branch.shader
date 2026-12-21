import sbox.surface.v1;
#include "sbox/shading.slangh"
#include "sbox/instancing.slangh"
#include "sbox/vertex_decompress.slangh"
#include "sbox/utils/normal_transform.slangh"

public struct BranchVertex
{
	public float3 Position : POSITION;
	public float4 Normal : NORMAL;
	public float4 Tangent : TANGENT;
	public float2 Uv : TEXCOORD0;
	public float2 Uv2 : TEXCOORD1;
	public float3 Weights : TEXCOORD3;
	public float3 Pivot : TEXCOORD4;
}

public struct BranchVaryings
{
	public float2 PrimaryUv;
	public float4 UvWind;
}

[ShaderFlag( "AnimatesVertices" ), ShaderFlag( "NeedsLightProbe" ),
	ShaderFlagOf( "DoNotCastShadows", "DoNotCastShadows" )]
public struct Branch : ISurface
{
	typealias VertexInput = BranchVertex;
	typealias Varyings = BranchVaryings;
	[Srgb, Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D AmbientOcclusion;
	Texture2D TransmissiveColor;
	Texture2D UvMotionMask;
	Texture2D TintMask;
	Texture2D Detail;
	Texture2D DetailMask;
	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, ParameterKey( "DetailTexture" ), Range( 0, 2 )] int DetailMode;
	float DetailBlendFactor = 1;
	float DetailBlendToFull;
	float2 DetailTexCoordScale = 1;
	float2 DetailTexCoordOffset;
	float DetailTexCoordRotation;
	[Feature] bool SecondaryUv;
	bool UseSecondaryUvForAmbientOcclusion = true;
	float TrunkDeflection;
	float TrunkDeflectionStart;
	float TrunkDeflectionEnd = 1;
	float BranchDeflection;
	float BranchDeflectionStart;
	float BranchDeflectionEnd = 1;
	float FrondPivotLength;
	bool JitterMotion;
	bool BranchMotionPerpendicular;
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

	float Wave( float phase )
	{
		return 0.5 * ( sin( phase * 0.71 ) + sin( phase * 1.6 ) );
	}

	float4 RotationAbout( float3 axis, float angle )
	{
		float sine, cosine;
		sincos( angle, sine, cosine );
		return float4( axis * sine, cosine );
	}

	void Bend( BranchVertex v, VertexStageInput stage, inout float3 position, inout float3 normal )
	{
		float3x3 transform = (float3x3)stage.ObjectToWorld;
		float3x3 axes = transpose( transform );
		float scale = sqrt( max( 0.5, max( length( axes[0] ), max( length( axes[1] ), length( axes[2] ) ) ) ) );
		float wind = length( stage.Wind ) / scale;
		float3 direction = normalize( mul( axes, g_vWindDirection.xyz ) + float3( 0, 0.0001, 0 ) );
		float3 lateral = cross( direction, float3( 0, 0, 1 ) );
		float3 trunkPivot = cross( lateral, direction ) * TrunkDeflectionStart;
		float3 origin = mul( stage.ObjectToWorld, float4( 0, 0, 0, 1 ) );
		float phase = frac( dot( origin, float3( 0.1 ) ) );
		float branchPhase = frac( dot( v.Pivot, float3( 1 ) ) + v.Weights.z + phase );
		float3 pivot = v.Pivot;
		float motion = 0;
		float trunk = TrunkDeflection * wind;
		if ( trunk > 0 )
		{
			float t = stage.Time + phase;
			float sway = Wave( t / scale );
			if ( JitterMotion ) sway += Wave( t * ( 12 + phase ) ) * FrondFlutter * 0.2;
			sway = lerp( sway, sway * 0.25 - 0.5, g_vWindStrengthFreqMulHighStrength.x );
			float3 axis = normalize( lerp( direction, lateral, Wave( t * 0.25 / scale ) * 0.5 + 0.5 ) );
			float weight = saturate( ( length( position - trunkPivot ) - TrunkDeflectionStart ) / max( TrunkDeflectionEnd, 0.00001 ) );
			float4 rotation = RotationAbout( axis, weight * trunk * sway );
			position = trunkPivot + QuaternionRotation( position - trunkPivot, rotation );
			pivot = trunkPivot + QuaternionRotation( pivot - trunkPivot, rotation );
			normal = normalize( QuaternionRotation( normal, rotation ) );
			motion = abs( trunk * sway );
		}

		float3 frondAxis = float3( 0, 1, 0 );
		if ( any( v.Pivot ) )
		{
			float3 side = cross( direction, normalize( pivot - trunkPivot ) );
			float3 along = cross( side, direction );
			float3 axis = BranchMotionPerpendicular ? along : side;
			frondAxis = BranchMotionPerpendicular ? side : along;
			float strength = BranchDeflection * wind * ( 1 + motion );
			if ( strength > 0 )
			{
				float delay = sqrt( max( 1, max( 0, length( position - pivot ) - BranchDeflectionStart ) / max( BranchDeflectionEnd, 0.00001 ) ) );
				float sway = Wave( ( stage.Time + branchPhase - delay ) * 4 );
				if ( JitterMotion ) sway += Wave( ( stage.Time + branchPhase ) * ( 12 + branchPhase ) ) * FrondFlutter * 0.2;
				float4 rotation = RotationAbout( axis, strength * sway );
				position = pivot + QuaternionRotation( position - pivot, rotation );
				normal = normalize( QuaternionRotation( normal, rotation ) );
				motion += abs( strength * sway );
			}
		}

		float3 arm = position - pivot;
		float distance = length( arm );
		float weight = saturate( ( distance - FrondDeflectionStart ) / max( FrondDeflectionEnd, 0.00001 ) ) * saturate( v.Weights.x );
		if ( weight == 0 || distance == 0 || FrondFlutter == 0 ) return;
		float facing = saturate( v.Weights.y * 1.05 - 0.025 );
		float3 radial = arm / distance;
		float3 bend = lerp( radial, cross( normal, cross( radial, normal ) ), facing );
		float3 tip = bend * ( FrondPivotLength / max( length( bend ), 0.00001 ) );
		float t = stage.Time + frac( v.Weights.z + branchPhase + ( v.Position.x + v.Position.y ) * FrondSpatialIncoherence * facing );
		float flutter = Wave( ( t - sqrt( max( 1, length( tip ) * 0.001 ) ) ) * ( 12 + branchPhase ) );
		float angle = FrondFlutter * saturate( 0.75 + motion * 0.25 ) * weight * ( 1 + 2 * sqrt( abs( dot( normal, direction ) ) * facing ) ) * wind / scale;
		float4 rotation = RotationAbout( lerp( frondAxis, cross( direction, normal ), facing ), angle * flutter );
		position += QuaternionRotation( tip, rotation ) - tip;
	}

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput stage, out Varyings values )
	{
		float3 position = v.Position;
		float3 normal;
		float4 tangent;
		DecompressNormalTangent( v.Normal, v.Tangent, normal, tangent );
		if ( any( stage.Wind ) ) Bend( v, stage, position, normal );

		SurfaceVertex o = {};
		o.Position = mul( stage.ObjectToWorld, float4( position, 1 ) );
		float3x3 transform = (float3x3)stage.ObjectToWorld;
		float mirror;
		o.Normal = TransformNormalInverseTranspose( normal, transform, mirror );
		float3 worldTangent = mul( transform, tangent.xyz );
		o.TangentU = normalize( worldTangent - o.Normal * dot( worldTangent, o.Normal ) );
		o.TangentV = cross( o.Normal, o.TangentU ) * tangent.w * mirror;
		o.VertexTint = GetExtraPerInstanceShaderData( stage.Instance ).vTint;
		o.Uv = v.Uv;
		o.Uv2 = v.Uv2;
		values.PrimaryUv = v.Uv * TexCoordScale + TexCoordOffset + stage.Time * TexCoordScrollSpeed;
		values.UvWind = 0;
		if ( AnimateUv )
		{
			float2 phase = stage.Time + v.Position.xy * SpatialIncoherence;
			float4 wave = phase.xxyy * float4( 1, 9, 1, 8 );
			values.UvWind = ( sin( wave * 1.42 ) + sin( wave * 3.2 ) ) * ( 0.5 * length( stage.Wind ) * v.Weights.x );
		}
		return o;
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
		o.Albedo = color.rgb * ( UseTintMask ? lerp( 1, tint, i.Sample( TintMask, uv ).r ) : tint );
		if ( DetailMode != 0 )
		{
			float sine, cosine;
			sincos( radians( DetailTexCoordRotation ), sine, cosine );
			float2 centered = i.Uv - 0.5;
			float2 detailUv = float2( dot( centered, float2( cosine, -sine ) ), dot( centered, float2( sine, cosine ) ) );
			detailUv = detailUv * DetailTexCoordScale + DetailTexCoordOffset + 0.5;
			float3 detail = i.Sample( Detail, detailUv ).rgb * ( 254.0 / 255.0 );
			float blend = max( i.Sample( DetailMask, uv ).r, DetailBlendToFull ) * DetailBlendFactor;
			if ( DetailMode == 1 ) o.Albedo *= lerp( 1, 2 * detail, blend );
			else
			{
				float3 gamma = pow( o.Albedo, 1.0 / 2.2 );
				float3 overlay = lerp( 1 - 2 * ( 1 - gamma ) * ( 1 - detail ), 2 * gamma * detail, step( gamma, 0.5 ) );
				o.Albedo = lerp( o.Albedo, pow( overlay, 2.2 ), blend );
			}
		}
		o.Normal = i.NormalFromHemiOctahedron( normal.rg );
		o.Roughness = normal.b;
		o.Metalness = Metalness;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, SecondaryUv && UseSecondaryUvForAmbientOcclusion ? i.Uv2 : uv ).r;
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
