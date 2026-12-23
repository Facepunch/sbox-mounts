// Marathon's own texture maps, read as the game stores them, so nothing has to be repacked when a model loads.
//   Color   - albedo; on a sheet of markings, alpha lays them over BaseColor.
//   Normal  - tangent-space normal, xyz in rgb.
//   Surface - gear (SurfaceLayout 0): metalness in red, smoothness in alpha.
//             environment (SurfaceLayout 1): smoothness in red, ambient occlusion in green.
//             baked (SurfaceLayout 2): metalness, smoothness, and glow: light above a half, occlusion below.
//             fitted (SurfaceLayout 3): metalness from red, smoothness from alpha and glow from Color's alpha, each scaled and offset.
import sbox.surface.v1;

[Features( FeatureSet.Common ), VertexLayout( VertexLayout.Common )]
public struct MarathonSurface : ISurface
{
	[Feature, AlphaTest] bool Cutout;
	[Feature, Blend( BlendMode.Alpha )] bool Blended;
	[Opacity] Texture2D Color;
	Texture2D Normal;
	Texture2D Surface;

	float3 BaseColor = float3( 1, 1, 1 );
	float3 BaseOffset = float3( 0, 0, 0 );
	float BaseGlow = 0.5;
	float BaseRoughness = 0.6;
	float BaseMetalness = 0;
	float HasNormal;
	float HasSurface;
	float SurfaceLayout;
	float2 MetalFit;
	float2 SmoothFit;
	float2 GlowFit;
	float MarkingSheet;
	float GlowStrength = 1.5;
	float NoTangents;     // the mesh has none: they are worked out from how the texture lies on the screen
	float OpacityInRed;
	float OpacityScale;
	float OpacityOffset = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float3 albedo = MarkingSheet > 0.5 ? lerp( BaseColor, color.rgb, color.a ) : color.rgb * BaseColor + BaseOffset;
		o.Albedo = albedo * i.VertexTint.rgb;
		o.Opacity = Cutout ? color.a : i.VertexTint.a;
		if ( Blended ) o.Opacity = saturate( (OpacityInRed > 0.5 ? color.r : color.a) * OpacityScale + OpacityOffset ) * i.VertexTint.a;

		float3 normalTs = float3( 0, 0, 1 );
		if ( HasNormal > 0.5 )
		{
			normalTs.xy = i.Sample( Normal, i.Uv ).rg * 2.0 - 1.00392163;
			normalTs.z = sqrt( saturate( 1.0 - dot( normalTs.xy, normalTs.xy ) ) );
		}
		float3 tangentU = i.TangentU, tangentV = i.TangentV;
		if ( NoTangents > 0.5 )
		{
			float3 along = ddx( i.Position ) * i.UvDdy.y - ddy( i.Position ) * i.UvDdx.y;
			along *= i.UvDdx.x * i.UvDdy.y - i.UvDdy.x * i.UvDdx.y < 0.0 ? -1.0 : 1.0;
			along -= i.Normal * dot( along, i.Normal );
			float length2 = dot( along, along );
			tangentU = length2 > 1e-20 ? along / sqrt( length2 ) : normalize( cross( abs( i.Normal.z ) > 0.9 ? float3( 1, 0, 0 ) : float3( 0, 0, 1 ), i.Normal ) );
			tangentV = cross( i.Normal, tangentU );
		}
		o.Normal = TransformNormal( normalTs, i.Normal, tangentU, tangentV );

		o.Roughness = BaseRoughness;
		o.Metalness = BaseMetalness;
		float glow = BaseGlow;
		if ( HasSurface > 0.5 )
		{
			float4 s = i.Sample( Surface, i.Uv );
			if ( SurfaceLayout < 0.5 )
			{
				o.Roughness = max( 1.0 - s.a, 0.05 );
				o.Metalness = s.r;
			}
			else if ( SurfaceLayout < 1.5 )
			{
				o.Roughness = max( 1.0 - s.r, 0.05 );
				o.AmbientOcclusion = s.g;
			}
			else if ( SurfaceLayout > 2.5 )
			{
				o.Metalness = saturate( s.r * MetalFit.x + MetalFit.y );
				o.Roughness = clamp( 1.0 - (s.a * SmoothFit.x + SmoothFit.y), 0.05, 1.0 );
				glow = color.a * GlowFit.x + GlowFit.y;
			}
			else
			{
				o.Metalness = s.r;
				o.Roughness = max( 1.0 - s.g, 0.05 );
				glow = s.b;
			}
		}
		// What gives off light gives back less of the light that falls on it, so white holograms don't blind.
		float light = saturate( glow * 2.0 - 1.03 );
		o.Emission = o.Albedo * light * GlowStrength;
		o.Albedo *= 1.0 - light;
		if ( SurfaceLayout > 1.5 ) o.AmbientOcclusion = saturate( glow * 2.0 + 0.03 );
	}
}
