HEADER
{
	Description = "Creation Engine water that's a mesh";
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_TRANSLUCENT, 0..1, "Translucent" );
}

MODES
{
	Forward();
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	#include "common/shared.hlsl"
	#include "creation/distant.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		return FinalizeVertex( i );
	}
}

PS
{
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	#include "common/pixel.hlsl"
	#include "common/classes/Depth.hlsl"
	#include "creation/shading.hlsl"

	// What it looks like where nothing says.
	float3 WaterShallow < Attribute( "WaterShallow" ); Default3( 0.02, 0.03, 0.03 ); >;
	float3 WaterDeep < Attribute( "WaterDeep" ); Default3( 0.002, 0.006, 0.007 ); >;
	float2 WaterFog < Attribute( "WaterFog" ); Default2( 0, 64 ); >;

	// The size of ripples in inches, how steep they are, and how fast they go.
	static const float RippleSize = 24;
	static const float RippleSlope = 0.04;
	static const float RippleSpeed = 0.8;
	static const float MinOpacity = 0.35;
	static const float Glossiness = 200;

	float2 Ripples( float2 position )
	{
		float2 p = position / RippleSize;
		float t = g_flTime * RippleSpeed;
		float2 slope = float2( cos( p.x * 1.3 + p.y * 0.7 + t ), cos( p.y * 1.1 - p.x * 0.5 + t * 1.2 ) );
		slope += float2( cos( p.x * 2.7 - p.y * 1.9 - t * 1.7 ), cos( p.y * 3.1 + p.x * 1.3 + t * 1.5 ) ) * 0.5;
		// Those that are smaller than pixels would only shimmer.
		return slope * RippleSlope * saturate( 1 - length( fwidth( p ) ) );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i );
		clip( IsLandLoaded( m.WorldPosition ) ? -1 : 1 );

		float2 ripples = Ripples( m.WorldPosition.xy );
		float3 up = normalize( i.vNormalWs );
		if ( up.z < 0 ) up = -up;
		m.Normal = normalize( up - float3( ripples, 0 ) );
		m.GeometricNormal = up;

		float depth = Depth::Linearize( i.vPositionSs.z, i.vPositionSs.xy );
		float through = max( Depth::GetLinear( i.vPositionSs.xy ) - depth, 0 );
		float deep = saturate( (through - WaterFog.x) / max( WaterFog.y - WaterFog.x, 1 ) );

		float3 view = CalculatePositionToCameraDirWs( m.WorldPosition );
		float fresnel = lerp( 0.02, 1, pow( 1 - saturate( dot( m.Normal, view ) ), 5 ) );

		m.Albedo = lerp( WaterShallow, WaterDeep, deep );
		m.Metalness = 0;
		m.Roughness = 0.05;
		m.Emission = 0;
		m.AmbientOcclusion = 1;
		m.Transmission = 0;
		m.Opacity = saturate( lerp( MinOpacity, 1, deep ) + fresnel );

		Received received = Receive( m, view, Glossiness );
		// The sky is as bright as what it lights.
		float3 sky = ToGamma( AmbientLight::From( m.WorldPosition, m.ScreenPosition, float3( 0, 0, 1 ) ) );
		float3 color = lerp( ToGamma( m.Albedo ) * received.Diffuse, sky, fresnel ) + received.Specular;
		return Finish( m, received, color, 1 );
	}
}
