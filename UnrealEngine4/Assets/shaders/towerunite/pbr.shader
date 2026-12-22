import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct TowerUnitePbr : ISurface
{
	[Feature] bool UseColorMap;
	[Feature] bool UseNormalMap;
	[Feature] bool UseEmissiveMap;
	[Feature] bool UseOpacityMap;
	[Feature] bool UseMaskMap;
	[Feature] bool UseRoughnessMap;
	[Feature] bool UseMetallicMap;
	[Feature] bool UseTintMask;
	[Feature] bool UseEnvCube;
	[Feature, AlphaTest] bool UseAlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool UseTranslucent;
	[Feature, Blend( BlendMode.Additive )] bool UseAdditiveBlend;
	[Feature, TwoSided] bool UseTwoSided;
	[Feature] bool Unlit;
	[Feature] bool UseWorldAligned;
	[Feature] bool UseColorAdjust;
	[Feature] bool UseEmissiveAlpha;

	[Srgb] Texture2D g_tColor;
	Texture2D g_tNormal;
	[Srgb] Texture2D g_tEmissive;
	Texture2D g_tOpacity;
	Texture2D g_tMask;
	Texture2D g_tRough;
	Texture2D g_tMetal;
	Texture2D g_tTintMask;
	TextureCube g_tEnvCube;
	float g_flEnvStrength = 0;
	float3 g_vColorTint = float3( 1, 1, 1 );
	float3 g_vEmissiveColor = float3( 0, 0, 0 );
	float g_flEmissiveScale = 1;
	float g_flRoughness = 0.65;
	float g_flMetalness = 0;
	float g_flAlphaCutoff = 0.333;
	float g_flOpacity = 1;
	float2 g_vUvScale = float2( 1, 1 );
	float2 g_vUvOffset = float2( 0, 0 );
	float g_flWorldTiling = 98.4;
	float g_flUvRotation = 0;
	float g_flHueShift = 0;
	float g_flDesaturation = 0;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 surfaceUv = i.Uv;
		if ( UseWorldAligned )
		{
			// Project along the axis the surface faces most, so walls do not stretch.
			float3 facing = abs( i.Normal );
			float2 plane = facing.z >= max( facing.x, facing.y ) ? i.Position.xy : ( facing.x > facing.y ? i.Position.yz : i.Position.xz );
			surfaceUv = plane / max( g_flWorldTiling, 1.0 );
		}
		float2 colorUv = surfaceUv * g_vUvScale + g_vUvOffset;
		if ( g_flUvRotation != 0 )
		{
			float turnSin, turnCos;
			sincos( g_flUvRotation * 6.2831853, turnSin, turnCos );
			float2 centered = colorUv - 0.5;
			colorUv = float2( centered.x * turnCos - centered.y * turnSin, centered.x * turnSin + centered.y * turnCos ) + 0.5;
		}
		float4 color = float4( 1, 1, 1, 1 );
		if ( UseColorMap )
			color = i.Sample( g_tColor, colorUv );
		if ( UseColorAdjust )
		{
			float hueSin, hueCos;
			sincos( g_flHueShift * 6.2831853, hueSin, hueCos );
			float3 axis = float3( 0.57735, 0.57735, 0.57735 );
			color.rgb = color.rgb * hueCos + cross( axis, color.rgb ) * hueSin + axis * dot( axis, color.rgb ) * ( 1 - hueCos );
			float luminance = dot( color.rgb, float3( 0.3, 0.59, 0.11 ) );
			color.rgb = max( lerp( color.rgb, float3( luminance, luminance, luminance ), g_flDesaturation ), 0 );
		}

		float3 tint = g_vColorTint;
		if ( UseTintMask )
		{
			float mask = i.Sample( g_tTintMask, colorUv ).r;
			tint = lerp( float3( 1, 1, 1 ), g_vColorTint, mask );
		}
		o.Albedo = color.rgb * tint * i.VertexTint.rgb;
		if ( Unlit )
			o.Albedo *= g_flEmissiveScale;

		if ( UseNormalMap )
		{
			float3 normalTs = ComputeNormalFromRGTexture( i.Sample( g_tNormal, colorUv ).rg );
			o.Normal = TransformNormal( normalize( normalTs ), i.Normal, i.TangentU, i.TangentV );
		}
		else
		{
			o.Normal = i.Normal;
		}

		float roughness = g_flRoughness;
		float metalness = g_flMetalness;
		float occlusion = 1;
		if ( UseMaskMap )
		{
			float3 arm = i.Sample( g_tMask, colorUv ).rgb;
			occlusion = arm.r;
			roughness *= arm.g;
			metalness = arm.b * g_flMetalness;
		}
		if ( UseRoughnessMap )
			roughness *= i.Sample( g_tRough, colorUv ).r;
		if ( UseMetallicMap )
			metalness *= i.Sample( g_tMetal, colorUv ).r;
		o.Roughness = saturate( roughness );
		o.Metalness = saturate( metalness );
		o.AmbientOcclusion = occlusion;

		float3 emissive = float3( 1, 1, 1 );
		if ( UseEmissiveMap )
		{
			float4 glow = i.Sample( g_tEmissive, colorUv );
			emissive = UseEmissiveAlpha ? glow.aaa : glow.rgb;
		}
		o.Emission = Unlit ? float3( 0, 0, 0 ) : emissive * g_vEmissiveColor * g_flEmissiveScale;
		if ( UseEnvCube && !Unlit )
		{
			float3 view = normalize( i.View );
			float3 normal = normalize( o.Normal );
			float3 reflected = reflect( -view, normal );
			float3 environment = i.Sample( g_tEnvCube, reflected ).rgb;
			float reflectivity = 0.25 + 0.75 * ( 1.0 - saturate( roughness ) );
			o.Emission += environment * g_flEnvStrength * reflectivity;
		}

		float opacity = g_flOpacity;
		if ( UseOpacityMap )
			opacity *= i.Sample( g_tOpacity, colorUv ).r;
		else if ( UseTranslucent || UseAlphaTest || UseAdditiveBlend )
			opacity *= color.a;

		o.Opacity = ( UseTranslucent || UseAlphaTest || UseAdditiveBlend ) ? opacity : 1;
		o.AlphaTestReference = g_flAlphaCutoff;
		o.Additive = UseAdditiveBlend;
		o.Unlit = Unlit;
	}
}
