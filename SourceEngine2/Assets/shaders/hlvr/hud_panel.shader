import sbox.surface.v1;

public struct PanelCoordinates
{
	public float4 Planes : TEXCOORD4;
}

[VertexLayout( VertexLayout.Common ), Blend( BlendMode.Alpha ), NoDepthWrite,
	ShaderFlag( "translucent" ), ShaderFlag( "NoZPrepass" )]
public struct HudPanel : ISurface
{
	typealias Varyings = PanelCoordinates;
	Texture2D ScanlinesMoving;
	Texture2D ScanlinesFlickering;
	Texture2D ScanlinesBrightPixels;
	[Attribute( "BlueNoise" )] Texture2D Noise;
	[Sampler( Filter.Bilinear, Address.Wrap )] SamplerState WrapSampler;
	float Animation1Scale = 1;
	float Animation1Speed = 0.125;
	float Animation1Strength = 1;
	float Flickering1Speed = 0.5;
	float Animation2Scale = 1;
	float Animation2Speed = 0.5;
	float Animation2Strength = 1;
	float Flickering2Speed = 0.25;
	float Fresnel1Power = 1;
	float Fresnel1Strength = 2;
	float Fresnel2Power = 2;
	float Fresnel2Strength = 8;
	[Color] float3 Fresnel1Color = float3( 1, 0.5, 0 );
	[Color] float3 Fresnel2Color = float3( 1, 0.8, 0.2 );
	float HotSpotStrength = 1;
	bool FogEnabled = true;

	public void Vertex( inout WorldVertexInput v, inout Varyings panel )
	{
		// Scanlines follow the rotated model. The bright pixels stay in object space.
		panel.Planes = float4( (v.Position - v.ObjectOrigin).xz, v.ObjectPosition.xz ) * 0.5;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Varyings.Planes.xy;
		float4 dx = i.VaryingsDdx.Planes, dy = i.VaryingsDdy.Planes;
		float flicker1 = ScanlinesFlickering.Get().SampleLevel( WrapSampler, float2( i.Time * Flickering1Speed, 0.5 ), 0 ).a;
		float flicker2 = ScanlinesFlickering.Get().SampleLevel( WrapSampler, float2( i.Time * Flickering2Speed, 0.5 ), 0 ).a;
		float bands = i.SampleGrad( ScanlinesFlickering, uv * 0.5 + float2( 0, flicker1 * 0.02 ), dx.xy * 0.5, dy.xy * 0.5 ).g - 0.5;
		float moving = i.SampleGrad( ScanlinesMoving, uv * Animation1Scale + float2( 0, i.Time * Animation1Speed ),
			dx.xy * Animation1Scale, dy.xy * Animation1Scale ).r * Animation1Strength;
		moving += i.SampleGrad( ScanlinesMoving, uv * Animation2Scale + float2( 0, i.Time * Animation2Speed ),
			dx.xy * Animation2Scale, dy.xy * Animation2Scale ).a * Animation2Strength;
		float rim = 1 - saturate( dot( i.View, i.Normal ) );
		float bright = i.SampleGrad( ScanlinesBrightPixels, i.Varyings.Planes.zw * 0.5, dx.zw * 0.5, dy.zw * 0.5 ).r;
		float first = saturate( bands * 2 + 0.5 ) * Fresnel1Strength * pow( rim, Fresnel1Power ) * (0.5 + moving) * flicker1;
		first = max( 0, first + max( 0, bright * HotSpotStrength * (1 + saturate( moving - 0.5 ) * 32) ) + rim * flicker1 );
		float second = max( 0, (bands * 0.5 + 0.5) * Fresnel2Strength * pow( rim, Fresnel2Power ) * (0.5 + moving) * flicker2 );
		float3 noise = saturate( Noise.SampleLevel( WrapSampler, uv * 0.25 + i.Time * float2( 3.1, 1 ), 0 ).rgb * 0.5 + 0.5 );
		o.Unlit = true;
		o.Albedo = 2 * noise * noise * (SrgbGammaToLinear( Fresnel1Color ) * first + SrgbGammaToLinear( Fresnel2Color ) * second );
		o.Opacity = saturate( first + second );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float3 color = o.Albedo;
		if ( FogEnabled && lighting.FogEnabled() )
			color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color / max( i.ToneMapScale, 0.000001 ), o.Opacity );
	}
}
