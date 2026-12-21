import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), ShaderFlag( "DoNotCastShadows" )]
public struct TankerSea : ISurface
{
	[Feature, TwoSided] bool RenderBackfaces;
	[Opacity] Texture2D Color;
	[Srgb] Texture2D Shoreline;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		// Ship coordinates in inches. A cross swell breaks up the downstream current.
		float2 p = i.Position.xy;
		float2 drift = p + float2( 0, 94 * i.Time );
		float2 swell = float2( sin( dot( drift, float2( .013, .023 ) ) + i.Time ),
			cos( dot( drift, float2( .019, -.011 ) ) - i.Time * .63 ) );
		float3 a = i.Sample( Color, (drift + 11 * swell) / 624 ).rgb;
		float2 crossWind = float2( p.x * .8 + p.y * .6, p.y * .8 - p.x * .6 );
		float3 b = i.Sample( Color, (crossWind + float2( -21, 48 ) * i.Time - swell * 4) / 379 ).rgb;
		float3 water = (a + b) * .46;
		float3 eye = normalize( i.Camera - i.Position );
		float grazing = pow( 1 - saturate( eye.z ), 4 );
		float2 ripple = float2( a.g - b.g, a.b + b.g - .045 ) + .01 * swell;
		float angle = atan2( -eye.y, -eye.x ) / 6.2831853 + .5;
		float height = clamp( eye.z * 2.4 + ripple.y * 3, .01, .98 );
		float3 shore = i.Sample( Shoreline, float2( angle + ripple.x * .16, height ) ).rgb;
		water = lerp( water, shore, grazing * .72 );

		// The turbulent stern trail spreads and dissipates downstream.
		float distanceAft = max( 0, -p.y - 750 );
		float across = abs( p.x ) - (540 + distanceAft * .18);
		float wake = exp( -abs( across ) / (95 + distanceAft * .035) ) *
			smoothstep( 0, 340, distanceAft ) * exp( -distanceAft / 3600 );
		water += float3( .14, .22, .24 ) * wake * saturate( (a.g + b.g - .018) * 13 );
		o.Albedo = water;
		o.Opacity = 1;
		o.Unlit = true;
		o.Specular = false;
		o.Roughness = 1;
		o.Metalness = 0;
	}
}
