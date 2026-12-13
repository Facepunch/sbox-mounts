#include "sbox/pass.slangh"

#include "sbox/common_features.slangh"

Feature( F_INDEXED, 0..1, "Palette-indexed surface" );
Feature( F_TRANSLUCENT, 0..1, "Translucent middle texture" );

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#include "sbox/shared.slangh"

#define CUSTOM_MATERIAL_INPUTS

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
	float4 vLightA : TEXCOORD2 < Semantic( None ); >; // type, max, min, phase
    float4 vLightB : TEXCOORD3 < Semantic( None ); >; // bright tics, dark tics, sector id, face adjust
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"

    nointerpolation float4 vLightA : TEXCOORD14;
    nointerpolation float4 vLightB : TEXCOORD15;
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

StructuredBuffer<float4> g_SectorLights < Attribute( "SectorLights" ); >;
int g_SectorLightCount < Attribute( "SectorLightCount" ); Default( 0 ); >;
float2 g_vFloorScrollOffset < Attribute( "FloorScrollOffset" ); Default2( 0.0, 0.0 ); >;

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	i.vTextureCoords.xy += frac( floor( g_flTime * 35.0 ) * v.vTexCoord2.xy + g_vFloorScrollOffset );
	i.vLightA = v.vLightA;
	i.vLightB = v.vLightB;
	uint sector = (uint)round( v.vLightB.z );
	if ( sector < g_SectorLightCount )
	{
		float4 light = g_SectorLights[sector];
		if ( light.x > 0 )
		{
			i.vLightA = float4( light.x == 2 ? 2 : 0, light.yzw );
			i.vLightB.xy = float2( 5, 35 );
		}
	}
	return FinalizeVertex( i );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

bool g_SectorFullbright < Attribute( "SectorFullbright" ); Default( 0 ); >;
float4 g_SheetData < Attribute( "BaseTextureSheet" ); >;
StaticCombo( S_INDEXED, F_INDEXED, Sys( ALL ) );
CreateInputTexture2D( PaletteIndices, Linear, 16, "None", "_indices", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
CreateInputTexture2D( LightTable, Srgb, 8, "None", "_table", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
Texture2DArray g_tPaletteIndices < Channel( R, Box( PaletteIndices ), Linear ); OutputFormat( R16 ); SrgbRead( false ); >;
Texture2D g_tLightTable < Channel( RGBA, Box( LightTable ), Srgb ); OutputFormat( RGBA8888 ); SrgbRead( true ); >;
SamplerState g_sSampler0 < Filter( Point ); AddressU( WRAP ); AddressV( WRAP ); >;

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
Texture2DArray  g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
#if S_TRANSLUCENT
	BoolAttribute( translucent, true );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
#else
	BoolAttribute( alphatest, true );
#endif

// 35 Hz
float g_flFps < Attribute( "FramesPerSecond" ); Default1( 4.375 ); >;

uint HashU( uint x )
{
	x ^= x >> 16; x *= 0x7feb352du;
	x ^= x >> 15; x *= 0x846ca68bu;
	x ^= x >> 16;
	return x;
}

// Effect types: 0 steady, 1 flicker, 2 strobe, 3 glow, 4 fire flicker
float EvalSectorLight( float4 a, float4 b )
{
	int   type   = (int)round( a.x );
	float maxL   = a.y;
	float minL   = a.z;
	float phase  = a.w;
	uint  sector = (uint)round( b.z );

	float tics = g_flTime * 35.0;
	uint  tic  = (uint)tics;

	if ( type == 1 ) // flicker
	{
		uint h = HashU( sector * 9781u + tic / 4u );
		return ( h % 100u ) < 21u ? minL : maxL;
	}

	if ( type == 2 ) // strobe
	{
		float period = b.x + b.y;
		float t = fmod( tics + phase, period );
		return t < b.x ? maxL : minL;
	}

	if ( type == 3 ) // glow
	{
		float half = max( ( maxL - minL ) / 8.0, 0.001 );
		float t = fmod( floor( tics ) + phase, half * 2.0 );
		float v = t < half ? t : half * 2.0 - t;
		return maxL - v * 8.0;
	}

	if ( type == 4 ) // fire flicker
	{
		uint h = HashU( sector * 6151u + tic / 4u );
		float amount = float( h & 3u ) * 16.0;
		return ( maxL - amount < minL ) ? minL : maxL - amount;
	}

	return maxL;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::From( i );

	uint width, height, arrayCount;
	if ( S_INDEXED ) g_tPaletteIndices.GetDimensions( width, height, arrayCount );
	else g_tColor.GetDimensions( width, height, arrayCount );
	float slice = fmod( floor( g_flTime * g_flFps ), arrayCount );

	float sector = clamp( floor( ( EvalSectorLight( i.vLightA, i.vLightB ) + i.vLightB.w ) / 16.0 ), 0.0, 15.0 );
	// Floors and ceilings group depth in bands of 16 map units.
	float inverseDepth = i.vPositionSs.w * 1.5;
	float nearLight = abs( i.vNormalWs.z ) < 0.5 ? min( 1280.0 * inverseDepth, 23.0 )
		: 80.0 / (1.0 + min( floor( 1.0 / (16.0 * inverseDepth) ), 127.0 ));
	int row = g_SectorFullbright ? 0 : (int)clamp( (15.0 - sector) * 4.0 - floor( nearLight ), 0.0, 31.0 );

	float3 uv = float3( i.vTextureCoords.xy, slice );
	float3 color;
	if ( S_INDEXED )
	{
		uint index = (uint)round( g_tPaletteIndices.Sample( g_sSampler0, uv ).r * 65535.0 );
		clip( (int)index - 256 );
		color = g_tLightTable.Load( int3( index & 255, row, 0 ) ).rgb;
	}
	else
	{
		float4 texel = g_tColor.Sample( g_sSampler0, uv );
		clip( texel.a - 0.5 );
		color = texel.rgb * pow( 1.0 - row / 32.0, 2.2 );
	}
	float opacity = S_TRANSLUCENT ? 0.66 : 1;
	if ( g_SectorFullbright ) return float4( color, opacity );

	m.Albedo = color;
	m.Normal = i.vNormalWs;
	m.TextureCoords = i.vTextureCoords.xy;
	m.Roughness = 1;
	m.Metalness = 0;
	m.AmbientOcclusion = 1;
	m.TintMask = 1;
	m.Opacity = opacity;
	m.Emission = 0;
	m.Transmission = 0;

	return ShadingModelStandard::Shade( i, m );
}
#endif
