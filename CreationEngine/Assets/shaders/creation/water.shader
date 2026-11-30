HEADER
{
	Description = "Creation Engine water";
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
	#define DEPTH_STATE_ALREADY_SET
	#include "common/pixel.hlsl"
	#include "common/classes/Depth.hlsl"
	#include "common/classes/ScreenSpaceTrace.hlsl"
	#include "creation/shading.hlsl"

	// Any number of them share one copy of what's behind, and nothing is drawn again for them. It's from what draws all
	// water of a scene at once, or else it's the engine's, which is only there after everything translucent.
	BoolAttribute( bWantsFBCopyTexture, true );
	Texture2D g_tWaterFrame < Attribute( "WaterFrame" ); SrgbRead( false ); >;
	bool HasWaterFrame < Attribute( "HasWaterFrame" ); Default( 0 ); >;

	RenderState( CullMode, NONE );
	RenderState( DepthEnable, true );
	RenderState( DepthFunc, GREATER_EQUAL );
	RenderState( DepthWriteEnable, true );

	SamplerState g_sWater < Filter( ANISO ); AddressU( WRAP ); AddressV( WRAP ); >;
	SamplerState g_sFrame < Filter( LINEAR ); AddressU( CLAMP ); AddressV( CLAMP ); >;

	Texture2D g_tFrame < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;
	Texture2D g_tRipples < Attribute( "WaterRipples" ); SrgbRead( false ); >;

	// What it looks like where nothing says.
	float3 WaterShallow < Attribute( "WaterShallow" ); Default3( 0.02, 0.03, 0.03 ); >;
	float3 WaterDeep < Attribute( "WaterDeep" ); Default3( 0.002, 0.006, 0.007 ); >;
	float3 WaterReflection < Attribute( "WaterReflection" ); Default3( 0.13, 0.19, 0.18 ); >;
	// How deep there's nothing left to see, how far above that the fog starts, and the power of its curve.
	float3 WaterFog < Attribute( "WaterFog" ); Default3( 62, 62, 3.7 ); >;
	// How much of what's reflected is what's there, how much is reflected when looking straight down, and how much of the
	// ripples' strength reflections have.
	float3 WaterReflects < Attribute( "WaterReflects" ); Default3( 1, 0.05, 0.34 ); >;
	// How far away more is reflected, and all there is.
	float2 WaterMirror < Attribute( "WaterMirror" ); Default2( 2254, 4608 ); >;
	// How far the bottom is moved, how sharp the sun is, and how bright.
	float3 WaterShine < Attribute( "WaterShine" ); Default3( 5, 1000, 3 ); >;
	// How sharp the sparkles are, and how bright.
	float2 WaterSparkle < Attribute( "WaterSparkle" ); Default2( 2200, 1.7 ); >;
	// Reflections, refraction, ripples and highlights.
	float4 WaterDepthControl < Attribute( "WaterDepthControl" ); Default4( 0.9, 0.5, 0.1, 0.2 ); >;

	// The inverse size of each layer of ripples.
	float4 RippleScales < Attribute( "RippleScales" ); Default4( 0, 0, 0, 0 ); >;
	float3 RippleStrengths < Attribute( "RippleStrengths" ); Default3( 0, 0, 0 ); >;
	// How far each layer goes in a second, as texture coordinates.
	float4 RippleSpeeds < Attribute( "RippleSpeeds" ); Default4( 0, 0, 0, 0 ); >;
	float2 RippleSpeedLast < Attribute( "RippleSpeedLast" ); Default2( 0, 0 ); >;

	// What the weather makes of every color of water, and the sky that's reflected where there is one.
	float3 WaterMultiplier < Attribute( "WaterMultiplier" ); Default3( 1, 1, 1 ); >;
	int CreationSkyIndex < Attribute( "CreationSkyIndex" ); Default( 0 ); >;
	// The color of the fog in front of the sky, and how much it hides.
	float4 CreationSkyFog < Attribute( "CreationSkyFog" ); Default4( 0, 0, 0, 0 ); >;
	bool g_bCreationSky < Attribute( "HasCreationSky" ); Default( 0 ); >;

	// How many steps reflections take.
	static const uint TraceSteps = 48;
	// How much less is seen from below for each inch, which is 0.002 for each of the game's units.
	static const float BelowFade = 0.002 / 0.5625;

	// A layer of ripples in the game's space.
	float3 SampleRipples( float2 position, float scale, float2 speed )
	{
		return g_tRipples.Sample( g_sWater, position * scale - speed * g_flTime ).xyz * 2 - 1;
	}

	// How the surface differs from a calm one, in the scene's space.
	float3 Ripples( float2 position )
	{
		// The game's east is the scene's right, and its north is forward.
		float2 p = float2( -position.y, position.x );
		float3 first = SampleRipples( p, RippleScales.x, RippleSpeeds.xy );
		float3 second = SampleRipples( p, RippleScales.y, RippleSpeeds.zw );
		float3 third = SampleRipples( p, RippleScales.z, RippleSpeedLast );
		if ( RippleScales.x <= 0 )
			return 0;

		// Only the first layer is a difference from a calm surface. The others make it less steep as well.
		float3 up = float3( 0, 0, 1 );
		float3 normal = normalize( up + (first - up) * RippleStrengths.x + second * RippleStrengths.y + third * RippleStrengths.z );
		return float3( normal.y, -normal.x, normal.z - 1 );
	}

	float3 SampleFrame( float2 uv )
	{
		if ( HasWaterFrame )
			return max( g_tWaterFrame.SampleLevel( g_sFrame, saturate( uv ), 0 ).rgb, 0 );
		return max( g_tFrame.SampleLevel( g_sFrame, saturate( uv ) * g_vFrameBufferCopyInvSizeAndUvScale.zw, 0 ).rgb, 0 );
	}

	float2 ToUv( float3 position )
	{
		float4 projected = Position3WsToPs( position );
		return projected.xy / max( projected.w, 0.001 ) * float2( 0.5, -0.5 ) + 0.5;
	}

	float3 Sky( float3 direction )
	{
		if ( !g_bCreationSky )
			return 0;
		float3 sky = Bindless::GetTextureCube( CreationSkyIndex ).SampleLevel( g_sTrilinearClamp, direction, 0 ).rgb;
		return lerp( sky, CreationSkyFog.rgb, CreationSkyFog.a );
	}

	// What's above the surface, as seen from below. It's in the frame as if the water went on that far.
	float3 SampleAbove( float2 uv, float3 view )
	{
		float2 screen = uv * g_vViewportSize.xy;
		float3 position = Depth::GetWorldPosition( screen );
		float3 scattered = Fog::Apply( position, screen, float3( 0, 0, 0 ) );
		float3 kept = Fog::Apply( position, screen, float3( 1, 1, 1 ) ) - scattered;
		float3 clear = max( SampleFrame( uv ) - scattered, 0 ) / max( kept, 0.02 );
		bool isSky = Depth::GetNormalized( screen ) <= 0;
		return lerp( Sky( -view ), clear, isSky ? 0 : saturate( kept.g * 10 ) );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init( i );
		clip( IsLandLoaded( m.WorldPosition ) ? -1 : 1 );

		float2 screen = i.vPositionSs.xy;
		float3 toEye = g_vCameraPositionWs - m.WorldPosition;
		float distance = length( toEye );
		float3 view = toEye / max( distance, 0.001 );
		float3 up = normalize( i.vNormalWs );
		if ( up.z < 0 ) up = -up;
		bool below = dot( up, view ) < 0;

		// How much water is looked through.
		float3 bottom = Depth::GetWorldPosition( screen );
		float through = max( dot( m.WorldPosition - bottom, view ), 0 );
		float deep = saturate( through / WaterFog.x );
		float sunk = saturate( through * abs( dot( up, view ) ) / WaterFog.x );
		// Only reflections and refraction go by how far it's looked through.
		float4 depthControl = below ? 1 : lerp( 1, float4( deep, deep, sunk, sunk ), WaterDepthControl );

		float3 normal = normalize( up + Ripples( m.WorldPosition.xy ) * depthControl.z );
		float3 calm = normalize( lerp( up, normal, WaterReflects.z ) );
		// The surface is moved, rather than what's behind it.
		float3 moved = m.WorldPosition + float3( normal.xy, 0 ) * WaterShine.x * depthControl.y;
		if ( below )
		{
			normal = -normal;
			calm = -calm;
			up = -up;
		}
		m.Normal = normal;
		m.GeometricNormal = up;

		// What's below, moved by ripples. What's above the surface isn't seen through it.
		float2 uv = CalculateViewportUv( screen );
		float2 movedUv = ToUv( moved );
		float2 movedScreen = movedUv * g_vViewportSize.xy;
		float surface = Depth::Linearize( i.vPositionSs.z, screen );
		if ( any( movedUv < 0 ) || any( movedUv > 1 ) || Depth::GetLinear( movedScreen ) < surface )
			movedUv = uv;
		float3 refracted = below ? SampleAbove( movedUv, view ) : SampleFrame( movedUv );

		// It's the sun that's on it, as everything else comes from the weather.
		m.Opacity = 1;
		m.Emission = 0;
		m.AmbientOcclusion = 1;
		// The game's highlights are around the reflection, and these are around the half vector, which is twice as wide.
		Received received = Receive( m, view, WaterShine.y * 4 );

		float3 shallow = ToGamma( WaterShallow ) * WaterMultiplier;
		float3 deepest = ToGamma( WaterDeep ) * WaterMultiplier;
		float hidden = below ? 0 : 1 - pow( saturate( (1 - deep) * WaterFog.x / WaterFog.y ), WaterFog.z );
		float3 body = lerp( ToGamma( refracted ), lerp( shallow, deepest, deep ), hidden );

		float fresnel = lerp( WaterReflects.y, 1, pow( 1 - saturate( dot( normal, view ) ), 5 ) );
		float near = saturate( (WaterMirror.y - distance) / (WaterMirror.y - WaterMirror.x) );
		if ( below )
			fresnel = 1 - (1 - fresnel) * saturate( 1 - distance * BelowFade );
		else
			fresnel = lerp( 1, fresnel * depthControl.x, near );
		float3 ray = reflect( -view, calm );
		ray.z = max( ray.z, 0.01 );
		float3 reflected = Sky( ray );
		float traced = 0;
		if ( below )
		{
			reflected = ToLinear( deepest );
		}
		else if ( fresnel * WaterReflects.x * near > 0.01 )
		{
			TraceResult trace = ScreenSpace::Trace( m.WorldPosition, normalize( ray ), TraceSteps );
			traced = trace.Confidence * near;
			if ( traced > 0 )
				reflected = lerp( reflected, SampleFrame( trace.HitUv ), traced );
		}
		float3 mirror = lerp( ToGamma( WaterReflection ) * WaterMultiplier, ToGamma( reflected ), WaterReflects.x );
		if ( below )
			mirror = lerp( shallow, mirror, 0.5 );

		float3 color = lerp( body, mirror, fresnel );
		if ( !below )
		{
			// It sparkles where it faces this way, which is (-0.099, -0.099, 0.99) in the game's space.
			float facing = saturate( dot( normal, float3( -0.099, 0.099, 0.99 ) ) );
			float3 sparkle = Sunlight( m ) * pow( facing, WaterSparkle.x ) * WaterSparkle.y;
			color += (received.Specular * WaterShine.z + sparkle) * depthControl.w;
		}
		color = min( color, Brightest );

		float4 result = float4( ToLinear( color ), 1 );
		if ( g_bWireframeMode )
			return g_vWireframeColor;
		if ( !g_bFogEnabled )
			return result;

		// What was taken from the frame already has the fog in it.
		float fogged = below ? 0 : (1 - hidden) * (1 - fresnel) + fresnel * WaterReflects.x * traced;
		return float4( lerp( Fog::Apply( m.WorldPosition, screen, result.rgb ), result.rgb, fogged ), 1 );
	}
}
