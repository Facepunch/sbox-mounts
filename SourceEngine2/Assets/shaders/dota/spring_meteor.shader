import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct SpringMeteor : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D Normal;
	Texture2D Specular;
	Texture2D TintMask;
	Texture2D AlphaTest;
	[Srgb] Texture2D TintCycleLookup;
	[Srgb] TextureCube CubeMapReflect;
	[Srgb] TextureCube CubeMapRefract;

	[Feature, ParameterKey( "TintMask" )] bool UseTintMask;
	[Feature, AlphaTest, ParameterKey( "AlphaTest" )] bool UseAlphaTest;
	[Feature] bool TintCycle;
	[Feature] bool TintCycleLookupTexture;
	[Feature] bool ReflectCubeMap;
	[Feature] bool RefractCubeMap;
	float2 TexCoordScale = 1;
	float2 TexCoordOffset;
	float3 ColorTint = 1;
	float3 ColorTint2 = 1;
	float TintMaskContrast = 1;
	float TintMaskCutOff = 1;
	float TintCycleSpeed = 1;
	float3 TintCycleWorldScale;
	float TintCycleMask;
	float TintCycleFresnel = 1;
	float BumpStrength = 1;
	float ReflectBumpStrength = 1;
	float RefractBumpStrength = 1;
	float ReflectRimPower = 8;
	float ReflectRimStrength = 1;
	float RefractionIndex = 1.2;
	float RefractInnerGlow = 1;
	float CubeMapPowerReflect = 1;
	float CubeMapPowerRefract = 1;
	float CubeMapScalarReflect = 1;
	float CubeMapScalarRefract = 1;
	float SpecularIntensity = 1;
	float MeteorBloom = 0.5;
	float MeteorBloomSaturation = 2;
	float MeteorBloomThreshold = 0.25;
	float Saturation = 1;
	float AlphaTestReference;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordScale + TexCoordOffset;
		i.UvDdx *= TexCoordScale;
		i.UvDdy *= TexCoordScale;
		float3 color = i.Sample( Color, uv ).rgb;
		// The retail texture packs reflectance, self-illumination and bloom in RGB.
		float3 masks = i.Sample( Specular, uv ).rgb;
		float3 normal = ComputeNormalFromRGTexture( i.Sample( Normal, uv ).ag );
		float3 bumped = TransformNormal( normal, i.Normal, i.TangentU, i.TangentV );
		o.Normal = normalize( lerp( i.Normal, bumped, BumpStrength ) );
		float grazing = 1 - saturate( dot( i.View, o.Normal ) );
		float mask = UseTintMask ? saturate( (i.Sample( TintMask, uv ).g - TintMaskCutOff) * TintMaskContrast + 1 ) : 0;
		float3 tint = lerp( ColorTint, ColorTint2, mask );
		if ( TintCycle )
		{
			float phase = frac( i.Time * TintCycleSpeed + dot( i.Position, TintCycleWorldScale ) + grazing * TintCycleFresnel );
			float3 cycle = TintCycleLookupTexture ? i.Sample( TintCycleLookup, float2( phase, 0.5 ) ).rgb
				: lerp( ColorTint, ColorTint2, 0.5 - 0.5 * cos( phase * 6.2831853 ) );
			tint = lerp( cycle, tint, saturate( mask * TintCycleMask ) );
		}
		float3 albedo = color * tint * i.VertexTint.rgb;
		o.Albedo = lerp( dot( albedo, float3( 0.2126, 0.7152, 0.0722 ) ), albedo, Saturation );
		o.SpecularScale = masks.r * SpecularIntensity;
		float3 light = o.Albedo * masks.g;
		if ( ReflectCubeMap )
		{
			float3 direction = reflect( -i.View, normalize( lerp( i.Normal, bumped, ReflectBumpStrength ) ) );
			light += pow( i.Sample( CubeMapReflect, direction ).rgb, CubeMapPowerReflect ) * CubeMapScalarReflect
				* masks.r * (1 + ReflectRimStrength * pow( grazing, ReflectRimPower ));
		}
		if ( RefractCubeMap )
		{
			float3 direction = refract( -i.View, normalize( lerp( i.Normal, bumped, RefractBumpStrength ) ), 1 / max( 1, RefractionIndex ) );
			light += pow( i.Sample( CubeMapRefract, direction ).rgb, CubeMapPowerRefract ) * CubeMapScalarRefract
				* tint * RefractInnerGlow * (1 - grazing);
		}
		float3 bloom = max( light - MeteorBloomThreshold, 0 );
		o.Emission = light + max( lerp( dot( bloom, float3( 0.2126, 0.7152, 0.0722 ) ), bloom, MeteorBloomSaturation ), 0 ) * masks.b * MeteorBloom;
		if ( UseAlphaTest ) o.Coverage = i.Sample( AlphaTest, uv ).g < AlphaTestReference ? 0 : 1;
	}
};
