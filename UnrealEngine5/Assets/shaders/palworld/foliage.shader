import sbox.surface.v1;

public struct PalworldFoliage : ISurface
{
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;
	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D LinearColor;
	bool UseLinearColor;
	Texture2D Normal;
	Texture2D Masks;
	[Srgb] Texture2D SrgbMasks;
	bool UseSrgbMasks;
	[Srgb] Texture2D Emission;
	[Srgb] Texture2D Subsurface;
	float4 Tint = 1;
	float2 UVScale = 1;
	float2 UVOffset;
	float AlphaTestReference;
	float NormalStrength;
	float EmissionStrength;
	float Roughness;
	float Metalness;
	float SpecularScale;
	float2 RoughnessAdjust;
	float2 MetalnessAdjust;
	float OcclusionAdd;
	int MaskLayout;
	float Contrast;
	float Saturation;
	float3 TransmissionColor;
	bool HasSubsurface;
	float UpNormalRate;
	float ObjectHeight;
	float BendSpeed;
	float ShakeSpeed;
	float3 Bend;
	float3 Shake;

	#include "lit.slangh"

	public float3 Displace( VertexSurfaceInput v )
	{
		float height = saturate( v.Position.z / ObjectHeight );
		float phase = dot( v.ObjectOrigin.xy, float2( 0.013, 0.017 ) );
		float wave = sin( phase + v.Time * BendSpeed );
		float flutter = sin( phase + dot( v.Position, float3( 0.07, 0.05, 0.11 ) ) + v.Time * ShakeSpeed );
		return v.Position + height * (height * Bend * wave + Shake * flutter);
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * UVScale + UVOffset;
		float4 color = UseLinearColor ? i.SampleGrad( LinearColor, uv, i.UvDdx * UVScale, i.UvDdy * UVScale )
			: i.SampleGrad( Color, uv, i.UvDdx * UVScale, i.UvDdy * UVScale );
		ReadSurface( i, uv, color, o );
		if ( !AlphaTest ) o.Opacity = i.VertexTint.a;
		o.Normal = normalize( lerp( o.Normal, float3( 0, 0, 1 ), UpNormalRate ) );
		if ( !HasSubsurface )
		{
			o.Transmission = o.Albedo * TransmissionColor;
			o.BackfaceTransmission = true;
		}
	}
}
