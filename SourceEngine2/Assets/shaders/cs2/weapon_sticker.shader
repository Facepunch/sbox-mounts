import sbox.surface.v1;

[VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct WeaponSticker : ISurface
{
	[Srgb] Texture2D Color;
	[Srgb( false )] Texture2D Normal;
	[Srgb( false )] Texture2D Metalness;
	Texture2D AmbientOcclusion;
	[Srgb] Texture2D Sticker0;
	[Srgb] Texture2D HoloSpectrumSticker0;
	[Srgb( false )] Texture2D NormalRoughnessSticker0;
	[Srgb( false )] Texture2D SfxMaskSticker0;
	[Sampler( Filter.Point, Address.Wrap )] SamplerState PointSampler;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState ClampSampler;
	[Color] float3 ColorTint = 1;
	[Color] float3 ColorTintSticker0 = 1;
	float ColorBoostSticker0 = 1;
	float SfxColorBoostSticker0 = 1;
	float TintSaturateSticker0 = 1;
	bool EnableSticker0 = true;
	bool HolographicSticker0;
	bool MetallicSticker0;
	bool AutomaticPBRColorFittingSticker0 = true;
	bool ClampSpectrumVSticker0 = true;
	bool FogEnabled = true;

	// levels holds the black point, brightness exponent and white point of the finish.
	float3 FitColor( float3 color, float boost, float3 levels, float black )
	{
		float3 weights = float3( 0.2125, 0.7154, 0.0721 );
		float luminance = dot( saturate( color * boost ), weights );
		float3 hue = normalize( max( color, 0.0003 ) ) * 1.06;
		float peak = max( color.r, max( color.g, color.b ) );
		float3 fitted = max( normalize( hue ) * (black * 1.732 / dot( hue, weights )),
			hue * lerp( levels.x, levels.z, saturate( pow( peak * boost, levels.y ) ) ) );
		fitted = lerp( fitted, min( levels.z, fitted + luminance * boost ), saturate( (boost - 1) / 63 ) );
		return lerp( black, fitted, sqrt( smoothstep( 0.0003, black, luminance ) ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 baseNormal = i.Sample( Normal, i.Uv );
		o.Albedo = i.Sample( Color, i.Uv ).rgb * ColorTint * i.VertexTint.rgb;
		o.Roughness = baseNormal.b;
		o.Normal = i.NormalFromHemiOctahedron( baseNormal.rg );
		o.Metalness = i.Sample( Metalness, i.Uv ).g;
		o.AmbientOcclusion = i.Sample( AmbientOcclusion, i.Uv ).r;
		o.Fog = FogEnabled;
		if ( !EnableSticker0 || any( i.Uv != saturate( i.Uv ) ) ) return;

		float4 sticker = i.Sample( Sticker0, i.Uv );
		float coverage = saturate( sticker.a * 12.75 );
		float4 packed = i.Sample( NormalRoughnessSticker0, i.Uv );
		float metal = MetallicSticker0 ? 1 : 0;
		float3 ink = lerp( sticker.rgb * lerp( 1, ColorTintSticker0, metal ), sticker.rgb, TintSaturateSticker0 * metal );
		if ( AutomaticPBRColorFittingSticker0 )
		{
			float luma = dot( saturate( sticker.rgb * ColorBoostSticker0 ), float3( 0.2125, 0.7154, 0.0721 ) );
			float black = lerp( 0.10, 0.45, smoothstep( 0.55, 0.0156, luma ) );
			float3 levels = float3( lerp( 0.045, black, metal ), -log2( 0.6 ), lerp( 0.85, 0.92, metal ) );
			ink = FitColor( ink, ColorBoostSticker0, levels, lerp( 0.045, 0.45, metal ) );
		}

		if ( HolographicSticker0 )
		{
			float4 pointMask = i.Sample( SfxMaskSticker0, i.Uv, PointSampler );
			float3 mask = lerp( pointMask.rgb, i.Sample( SfxMaskSticker0, i.Uv ).rgb, pointMask.a );
			if ( mask.r > 0 )
			{
				float phase = dot( i.View, i.Normal - i.SunDirection );
				float2 uv = float2( mask.g + phase, mask.b );
				float3 filtered = ClampSpectrumVSticker0
					? i.Sample( HoloSpectrumSticker0, float2( frac( uv.x ), uv.y ), ClampSampler ).rgb
					: i.Sample( HoloSpectrumSticker0, uv ).rgb;
				float3 spectrum = lerp( i.SampleLevel( HoloSpectrumSticker0, uv, 0, PointSampler ).rgb, filtered, pointMask.a );
				ink = lerp( ink, FitColor( spectrum, SfxColorBoostSticker0, float3( 0.05, -log2( 0.65 ), 0.85 ), 0.05 ), mask.r );
				metal *= 1 - mask.r;
			}
		}

		o.Albedo = lerp( o.Albedo, saturate( ink ), coverage );
		float3 stickerNormal = normalize( o.Normal + i.NormalFromHemiOctahedron( packed.rg ) * (2 * coverage) );
		o.Normal = normalize( lerp( o.Normal, stickerNormal, coverage ) );
		o.Roughness = lerp( o.Roughness, packed.b, coverage );
		o.Metalness = lerp( o.Metalness, metal, coverage );
		o.AmbientOcclusion = lerp( o.AmbientOcclusion, min( pow( o.AmbientOcclusion, 0.75 ), 0.5 + 0.5 * coverage ), coverage );
	}
}
