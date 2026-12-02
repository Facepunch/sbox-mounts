CreateInputTexture2D( SourceLightWarp, Linear, 8, "None", "_color", "Source 1", Default4( 0.5, 0.5, 0.5, 1 ) );
Texture2D g_tSourceLightWarp < Channel( RGB, Box( SourceLightWarp ), Linear ); OutputFormat( RGBA8888 ); SrgbRead( false ); >;
float g_flSourceHasLightWarp < Default( 0 ); >;
float g_flSourceRimExponent < Default( 0 ); >;
float g_flSourceRimBoost < Default( 1 ); >;
float g_flSourceRimMask < Default( 0 ); >;

void SourceModelLighting( inout LightingTerms_t lighting, float facing, float normalZ, float exponentAlpha )
{
	if ( g_flSourceHasLightWarp > 0 )
	{
		// Map HDR direct light onto the authored ramp while preserving light color and intensity.
		float intensity = dot( lighting.vDiffuse, float3( 0.2126, 0.7152, 0.0722 ) );
		float3 ramp = g_tSourceLightWarp.SampleLevel( g_sBilinearClamp, float2( intensity / (1 + intensity), 0.5 ), 0 ).rgb;
		lighting.vDiffuse *= lerp( 1, 2 * ramp, 0.35 );
	}
	if ( g_flSourceRimExponent > 0 )
	{
		float mask = lerp( 1, exponentAlpha, g_flSourceRimMask );
		// Reserve the rim for grazing angles. The authored boost belongs to the ambient term.
		float rim = pow( 1 - facing, 4 + g_flSourceRimExponent ) * mask;
		lighting.vSpecular += lighting.vIndirectDiffuse * (rim * saturate( normalZ ) * g_flSourceRimBoost);
	}
}
