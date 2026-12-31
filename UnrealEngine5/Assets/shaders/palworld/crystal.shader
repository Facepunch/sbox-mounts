import sbox.surface.v1;

public struct PalworldCrystal : ISurface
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
	Texture2D DetailNormal;
	[Srgb] Texture2D DetailColor;
	float2 DetailScale = 1;
	float DetailStrength;
	float DiffuseBlend;
	Texture2D CrystalMask;
	float MaskTiling;
	float RimPosition;
	float2 BaseIntensity;
	Texture2D Thickness;
	Texture2D Cracks;
	Texture2D Interior;
	Texture2D Bubbles;
	Texture2D Cloud;
	float EmissionContrast;
	float3 Glow;
	float3 Rim;
	float RimPower;
	float3 CrackColor;
	float2 CrackScale;
	float2 InteriorScale;
	float2 BubbleScale;
	float3 TopGlow;
	float3 BottomGlow;
	float3 FogColor;
	float FogDensity;
	float2 CloudSpeed;
	int CrystalType;

	#include "lit.slangh"

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * UVScale + UVOffset;
		float2 dx = i.UvDdx * UVScale, dy = i.UvDdy * UVScale;
		float4 color = UseLinearColor ? i.SampleGrad( LinearColor, uv, dx, dy )
			: i.SampleGrad( Color, uv, dx, dy );
		float4 packed = ReadSurface( i, uv, color, o );
		o.Opacity = Tint.a * i.VertexTint.a;
		float2 detail = i.Uv * DetailScale;
		if ( DetailStrength != 0 )
		{
			float2 rg = i.SampleGrad( DetailNormal, detail, i.UvDdx * DetailScale, i.UvDdy * DetailScale ).rg;
			float3 n = ReadNormal( rg, DetailStrength );
			o.Normal = normalize( o.Normal + i.TangentU * n.x + i.TangentV * n.y );
		}
		if ( DiffuseBlend > 0 )
		{
			float3 pattern = i.SampleGrad( DetailColor, detail, i.UvDdx * DetailScale, i.UvDdy * DetailScale ).rgb;
			o.Albedo *= lerp( 1, pattern * 2, DiffuseBlend );
		}
		if ( CrystalType == 0 )
		{
			// SSOpacity controls how much light passes through the crystal, not its silhouette.
			float opacity = i.SampleGrad( Thickness, uv, dx, dy ).r;
			o.Transmission *= 1 - opacity;
			float3 emissive = EmissionStrength > 0 ? o.Emission / EmissionStrength : i.SampleGrad( Emission, uv, dx, dy ).rgb;
			o.Emission = pow( max( emissive, 0 ), EmissionContrast ) * (Glow + EmissionStrength);
			return;
		}

		float2 view = float2( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ) );
		float edge = 1 - saturate( dot( i.View, o.Normal ) );
		edge = pow( saturate( (edge - RimPosition) / max( 1 - RimPosition, 0.001 ) ), RimPower );
		float2 crackUV = uv * CrackScale.x + view * CrackScale.y;
		float cracks = i.SampleGrad( Cracks, crackUV, dx * CrackScale.x, dy * CrackScale.x ).r;
		if ( CrystalType == 2 )
		{
			o.Albedo = lerp( o.Albedo, FogColor, saturate( FogDensity ) );
			o.Emission += CrackColor * cracks + Rim * edge;
			return;
		}

		// Offset the interior samples relative to the shell without ray marching.
		float2 depthUV = uv * InteriorScale.x + view * InteriorScale.y;
		float height = i.SampleGrad( Interior, depthUV, dx * InteriorScale.x, dy * InteriorScale.x ).r;
		float bubbles = i.SampleGrad( Bubbles, uv * BubbleScale.x + view * InteriorScale.y * height,
			dx * BubbleScale.x, dy * BubbleScale.x ).r * BubbleScale.y;
		float cloud = i.SampleGrad( Cloud, depthUV + i.Time * CloudSpeed, dx * InteriorScale.x, dy * InteriorScale.x ).g;
		float3 mask = i.SampleGrad( CrystalMask, uv * MaskTiling, dx * MaskTiling, dy * MaskTiling ).rgb;
		o.Albedo *= max( 0, lerp( BaseIntensity.x, BaseIntensity.y, height ) );
		o.Metalness *= Metalness;
		o.Roughness *= Roughness;
		o.Emission = Glow * packed.b + Rim * edge * mask.g + CrackColor * cracks * mask.r * color.rgb;
		o.Emission += lerp( BottomGlow, TopGlow, height ) * (cloud + bubbles) * packed.a * mask.b * color.rgb;
	}
}
