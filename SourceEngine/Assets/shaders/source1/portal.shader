import sbox.surface.v1;

#include "sbox/engine.slangh"
#include "sbox/classes/bindless.slangh"

// Draw the linked camera inside the opening and blend the static rim over it.
// An oblique view can round the portal and its supporting wall to the same depth.
[VertexLayout( VertexLayout.Common ), Translucent, Blend( BlendMode.Premultiplied ), NoDepthWrite, DepthBias( 4, 0.01 )]
public struct Portal : ISurface
{
	[Attribute( "PortalView" )] Texture2D View;
	[Attribute( "PortalHistory" )] bool History;
	[Attribute( "PortalUvOrigin" )] float3 UvOrigin;
	[Attribute( "PortalUvDx" )] float3 UvDx;
	[Attribute( "PortalUvDy" )] float3 UvDy;
	[Attribute( "PortalHasView" )] bool HasView;
	[Attribute( "PortalRefractionIndex" )] int RefractionIndex;
	[Attribute( "PortalLeft" )] float3 Left;
	[Attribute( "PortalUp" )] float3 Up;
	[Attribute( "PortalCapCenter" )] float3 CapCenter;
	[Attribute( "PortalCapSize" )] float2 CapSize;

	[Attribute( "PortalColor" ), Srgb] Texture2D PortalColor;
	[Attribute( "PortalNoise" )] Texture2D Noise;
	[Attribute( "PortalOpen" )] float OpenAmount = 1;
	[Attribute( "PortalStatic" )] float StaticAmount;
	[Attribute( "PortalColorScale" )] float ColorScale = 4;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ClampFilter;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState NoiseFilter;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Unlit = true;
		o.Fog = false;
	}

#if PROGRAM != VFX_PROGRAM_VS
	static float Smooth( float x ) { return x * x * ( 3 - 2 * x ); }

	static float2 ScreenUv( float3 positionWs )
	{
		float4 clip = Position3WsToPs( positionWs );
		return clip.xy / clip.w * float2( 0.5, -0.5 ) + 0.5;
	}

	// Inside the oval, the scene is drawn pulled in toward the middle by up to
	// 32 units along the surface while the portal opens, ringed by a slight darkening.
	float3 Refraction( float3 positionWs, float2 screenPosition, float2 p, float d, float open )
	{
		float edgeFade = 1 - pow( saturate( d ), 64 );
		float pinch = Smooth( saturate( ( 1.5 * open - d ) * 2 / max( open, 0.0001 ) ) );
		float2 toward = -( p / max( d, 0.0001 ) ) * open * open * edgeFade * pinch * 32;
		// p.x runs along the portal's left and p.y down it.
		float3 offset = Left * toward.x - Up * toward.y;
		// The offset projected to the screen, added to where this pixel already is.
		float2 shift = ScreenUv( positionWs + offset ) - ScreenUv( positionWs );
		float2 uv = saturate( CalculateViewportUv( screenPosition ) + shift );
		float3 scene = Bindless::GetTexture2D( RefractionIndex ).SampleLevel( ClampFilter, uv, 0 ).rgb;

		float inner = open * open - 0.01;
		float ring = saturate( ( d - inner ) / ( saturate( 2 * open ) - inner ) );
		return scene * ( abs( 2 * ring - 1 ) * 0.15 + 0.85 );
	}

#endif

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
#if PROGRAM != VFX_PROGRAM_VS
		Evaluate( i, o );
		// Portal's mesh has u = 0 on its right edge and v = 0 at its top; this quad's u runs the other way.
		float2 uv = float2( 1 - i.Uv.x, i.Uv.y );
		if ( CapSize.x > 0 )
		{
			// Fill only the rays cut by the near plane. The wall surface handles
			// the rest of the opening with its normal depth test.
			float3 normal = cross( Left, Up );
			float3 eye = g_vCameraPositionWs - CapCenter;
			float facing = dot( normal, i.View );
			if ( facing <= 0 ) discard;
			float distance = max( 0, dot( normal, eye ) ) / facing;
			if ( -dot( i.View, i.CameraDirection ) * distance > i.NearPlane ) discard;
			float3 hit = eye - i.View * distance;
			uv = 0.5 + float2( dot( hit, Left ), -dot( hit, Up ) ) / CapSize;
			if ( any( uv < 0 ) || any( uv > 1 ) ) discard;
		}

		// The oval is a little smaller than the quad, and the noise covers 0.3 of
		// its texture across the portal, scaled with the opening and scrolling both ways along u.
		float open = Smooth( saturate( OpenAmount ) );
		float radius = open * open;
		float2 t0 = uv * 1.075 - 0.0375;
		float2 noiseUv = ( ( uv - 0.5 ) / clamp( OpenAmount + 0.001, 0, 1 ) + 0.5 ) * 0.3;
		float4 t5 = float4( noiseUv + float2( 0.0275, 0 ) * i.Time, noiseUv + float2( -0.0275, 0 ) * i.Time );

		float d = length( t0 * 2 - 1 );

		// A band from radius - 0.3 out to the edge, falling off over 0.075 outside it.
		float inside = radius - d >= 0 ? 1 : 0;
		float band = saturate( ( d - ( radius - 0.3 ) ) / 0.3 );
		float outer = 1 - saturate( ( d - radius ) * 13.333333 );
		float edge = lerp( outer, band, inside );

		float clarity = 1 - saturate( StaticAmount );
		float strength = max( saturate( open * 2.5 ), 1 - clarity );
		float e = edge * strength;

		// The static: noise read through itself, twice, so it churns rather than just scrolls.
		float2 n0 = Noise.Sample( NoiseFilter, t5.xy ).xy;
		float2 n1 = Noise.Sample( NoiseFilter, t5.wz - n0 * 0.02 ).xy;
		float2 n2 = Noise.Sample( NoiseFilter, t5.xy - n1 * 0.02 ).xy;
		float noise = ( n1.y + n2.y ) * 0.5;

		float rim = 1 - Smooth( saturate( ( noise - e + 0.875 ) / 1.75 ) );
		float fill = 1 - Smooth( saturate( clarity / max( noise, 0.0001 ) ) );
		float coverage = saturate( e * rim + inside * fill );

		// Brighter toward the bottom of the oval.
		float height = pow( abs( t0.y ), 1.5 ) * 0.8 + 0.2;
		float rampU = coverage * 1.5 * sqrt( rim ) * height;
		float3 color = saturate( PortalColor.SampleLevel( ClampFilter, float2( rampU, rampU ), 0 ).rgb * ColorScale );
		float alpha = saturate( coverage * 1.5 );

		// Stage 1: inside the opening the linked view replaces the wall, and the overlay blends over it.
		if ( inside > 0 && HasView )
		{
			float2 screen = CalculateViewportUv( i.ScreenPosition.xy );
			if ( History )
			{
				float3 projected = UvOrigin + i.Uv.x * UvDx + i.Uv.y * UvDy;
				if ( projected.z <= 0 ) discard;
				screen = projected.xy / projected.z;
				if ( any( screen < 0 ) || any( screen > 1 ) ) discard;
			}
			float3 view = View.SampleLevel( ClampFilter, screen, 0 ).rgb;
			return float4( lerp( view, color, alpha ), 1 );
		}

		// Stage 0, only drawn while the portal is opening.
		if ( OpenAmount < 1 && d <= 1 )
		{
			float2 p = t0 * 2 - 1;
			float3 behind = Refraction( i.Position, i.ScreenPosition.xy, p, d, open );
			return float4( lerp( behind, color, alpha ), 1 );
		}

		if ( alpha <= 0 ) discard;
		return float4( color * alpha, alpha );
#else
		return 0;
#endif
	}
}
