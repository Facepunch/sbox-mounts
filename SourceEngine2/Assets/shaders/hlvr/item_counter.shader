import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), Blend( BlendMode.Premultiplied ), NoDepthWrite, ShaderFlag( "translucent" )]
public struct ItemCounter : ISurface
{
	[Feature, ParameterKey( "Grid" )] bool UseGrid;
	[Feature] bool Radial;
	[Feature] bool AdditiveBlend;
	[ParameterKey( "g_vGrid" )] float2 GridSize = 4;
	float2 Fullness = 0.5;
	bool RowMajor = true;
	int Count = 7;
	float InnerRadius = 0.25;
	float Roundness = 0.1;
	float Percentage = 0.25;
	float Brightness;
	bool FogEnabled = true;
	[Srgb] Texture2D OnGradient;
	[Color] float3 OnTint = 1;
	[Color] float3 OffColor;
	[Color] float3 LineColor = 1;
	[Color] float3 BackgroundColor;
	float OnAlpha = 1;
	float OffAlpha = 1;
	float LineAlpha;
	float BackgroundAlpha;

	static float Edge( float distance )
	{
		return saturate( 0.5 + distance / max( fwidth( distance ), 0.000001 ) );
	}

	static float4 Tint( float3 color, float alpha )
	{
		return float4( SrgbGammaToLinear( color ) * alpha, alpha );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;
		float2 centered = uv * 2 - 1;
		float radius = length( centered );
		float4 off = Tint( OffColor, OffAlpha );
		float4 background = Tint( BackgroundColor, BackgroundAlpha );
		float4 result;
		if ( UseGrid )
		{
			float2 grid = max( GridSize, 1 );
			float2 cellSize = 1 / grid;
			if ( Radial )
			{
				cellSize.x *= 6.2831853 * radius;
				uv = float2( atan2( -centered.x, centered.y ) / 6.2831853 + 0.5,
					saturate( (radius - InnerRadius) / max( 1 - InnerRadius, 0.000001 ) ) );
			}

			float2 cell = floor( uv * grid );
			float index = RowMajor ? cell.y * grid.x + cell.x : cell.x * grid.y + cell.y;
			float t = (Count - 0.5) / (grid.x * grid.y);
			float4 on = Tint( OnTint, OnAlpha );
			on.rgb *= OnGradient.Get().SampleLevel( g_MaterialFiltering, t.xx, 0 ).rgb;
			float2 halfSize = 0.5 * Fullness * cellSize;
			float rounding = Roundness * min( halfSize.x, halfSize.y );
			float2 d = abs( frac( uv * grid ) - 0.5 ) * cellSize - halfSize + rounding;
			float dist = length( max( d, 0 ) ) + min( max( d.x, d.y ), 0 ) - rounding;
			result = lerp( index < Count ? on : off, Tint( LineColor, LineAlpha ), Edge( dist + 0.003 ) );
			result = lerp( result, background, Edge( dist ) );
		}
		else
		{
			float dist = uv.x - Percentage;
			if ( Radial )
			{
				float angle = frac( (-atan2( -centered.x, -centered.y ) / 6.2831853) - Percentage * 0.5 );
				dist = min( angle, 1 - angle ) * 6.2831853 - Percentage * 3.14159265;
			}
			float4 on = Tint( OnTint, OnAlpha );
			on.rgb *= OnGradient.Get().SampleLevel( g_MaterialFiltering, Percentage.xx, 0 ).rgb;
			result = lerp( on, off, Percentage <= 0 ? 1 : (Percentage >= 1 ? 0 : Edge( dist )) );
			if ( Radial )
				result = lerp( result, background, Edge( max( InnerRadius - radius, radius - 1 ) ) );
		}

		o.Unlit = true;
		o.Albedo = result.rgb * exp2( Brightness );
		o.Opacity = AdditiveBlend ? 0 : result.a;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float3 color = o.Albedo;
		if ( FogEnabled && lighting.FogEnabled() )
			color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, o.Opacity );
	}
}
