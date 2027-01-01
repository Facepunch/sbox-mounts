import sbox.surface.v1;

public struct PalworldEnvironment : ISurface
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
	[Srgb] Texture2D DetailColor;
	Texture2D DetailNormal;
	float2 DetailScale;
	float2 DetailBlend;
	bool HasDetailMask;
	Texture2D DetailMask;
	float3 DetailTint;
	float2 DetailRoughness;
	[Srgb] Texture2D TopColor;
	Texture2D TopNormal;
	Texture2D TopMasks;
	[Srgb] Texture2D TopSubsurface;
	float2 TopScale;
	float3 TopTint;
	float3 TopTransmission;
	float TopRate;
	float TopRoughness;
	float TopSpecular;
	float TopNormalStrength;
	float TopNoise;
	bool HasTop;
	bool HasTopMasks;
	bool HasTopSubsurface;
	[Srgb] Texture2D Dirt;
	float DirtStrength;
	Texture2D Height;
	float HeightRatio;

	#include "lit.slangh"

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * UVScale + UVOffset;
		if ( HeightRatio != 0 )
		{
			float2 view = float2( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ) );
			float2 shift = view * HeightRatio / max( 0.1, dot( i.Normal, i.View ) );
			float2 du = i.UvDdx * UVScale, dv = i.UvDdy * UVScale;
			// Find the intersection in the height field, then interpolate between the two bracketing samples.
			float previous = 1 - i.SampleGrad( Height, uv, du, dv ).r;
			const int steps = 8;
			[loop] for ( int j = 1; j <= steps; ++j )
			{
				float t = float( j ) / steps;
				float delta = 1 - i.SampleGrad( Height, uv - shift * t, du, dv ).r - t;
				if ( delta <= 0 )
				{
					uv -= shift * (t + delta / max( previous - delta, 0.0001 ) / steps);
					break;
				}
				previous = delta;
			}
		}
		float4 color = UseLinearColor ? i.SampleGrad( LinearColor, uv, i.UvDdx * UVScale, i.UvDdy * UVScale )
			: i.SampleGrad( Color, uv, i.UvDdx * UVScale, i.UvDdy * UVScale );
		ReadSurface( i, uv, color, o );
		if ( !AlphaTest ) o.Opacity = i.VertexTint.a;

		float2 detail = i.Uv * DetailScale, dx = i.UvDdx * DetailScale, dy = i.UvDdy * DetailScale;
		float mask = HasDetailMask ? i.Sample( DetailMask, i.Uv ).r : 1;
		if ( DetailBlend.x != 0 )
		{
			float3 pattern = i.SampleGrad( DetailColor, detail, dx, dy ).rgb;
			if ( HasDetailMask )
			{
				float weight = saturate( mask * DetailBlend.x );
				o.Albedo = lerp( o.Albedo, pattern * DetailTint * i.VertexTint.rgb, weight );
				o.Roughness = lerp( o.Roughness, saturate( o.Roughness * DetailRoughness.x + DetailRoughness.y ), weight );
			}
			else o.Albedo *= lerp( 1, pattern * 2, DetailBlend.x );
		}
		if ( DetailBlend.y != 0 )
		{
			float3 n = ReadNormal( i.SampleGrad( DetailNormal, detail, dx, dy ).rg, DetailBlend.y * mask );
			o.Normal = normalize( o.Normal + i.TangentU * n.x + i.TangentV * n.y );
		}
		if ( DirtStrength != 0 )
			o.Albedo *= lerp( 1, i.Sample( Dirt, i.Uv ).rgb, DirtStrength );

		if ( HasTop )
		{
			float2 top = i.Uv * TopScale;
			dx = i.UvDdx * TopScale;
			dy = i.UvDdy * TopScale;
			float4 coat = i.SampleGrad( TopColor, top, dx, dy );
			float slope = lerp( i.Normal.z, o.Normal.z, TopNoise );
			float weight = smoothstep( 1 - TopRate, 1, slope );
			o.Albedo = lerp( o.Albedo, coat.rgb * TopTint * i.VertexTint.rgb, weight );
			if ( TopNormalStrength != 0 )
			{
				float3 n = ReadNormal( i.SampleGrad( TopNormal, top, dx, dy ).rg, TopNormalStrength );
				o.Normal = normalize( lerp( o.Normal, i.ToWorld( n ), weight ) );
			}
			float4 m = float4( 0, TopRoughness, 1, 1 );
			if ( HasTopMasks ) m = i.SampleGrad( TopMasks, top, dx, dy );
			o.Metalness = lerp( o.Metalness, m.r, weight );
			o.Roughness = lerp( o.Roughness, m.g, weight );
			o.AmbientOcclusion = lerp( o.AmbientOcclusion, m.b, weight );
			o.SpecularScale = lerp( o.SpecularScale, TopSpecular * m.a, weight );
			if ( HasTopSubsurface )
			{
				o.Transmission = lerp( o.Transmission, i.SampleGrad( TopSubsurface, top, dx, dy ).rgb * TopTransmission, weight );
				o.BackfaceTransmission = true;
			}
		}
	}
}
