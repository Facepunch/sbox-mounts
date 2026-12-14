import sbox.surface.v1;

public struct WaterCoordinates
{
	public float2 WorldUv;
}

[VertexLayout( VertexLayout.Standard ), Translucent, NoDepthWrite,
	ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct RiverWater : ISurface
{
	typealias Varyings = WaterCoordinates;
	Texture2D Flow;
	Texture2D Noise;
	Texture2D Normal;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ClampSampler;
	[Feature] bool FlowNormals;
	[Feature] bool UseFogColor;
	[Feature] bool ForceFogOverride;
	float FlowTimeScale = 1;
	float WorldPositionScale = 1;
	float NoiseUvScale = 1;
	float NoiseStrength = 1;
	float NormalUvScale = 1;
	float NormalFlowTimeIntervalInSeconds = 0.4;
	float NormalFlowUvScrollDistance = 0.25;
	float NormalFlowLerpExp = 1;
	float BumpStrength = 1;
	float WaterDepth = 35;
	float ForceFogOverrideMin;
	float ForceFogOverrideMax = 1;
	float3 WaterFogColor = 1;
	float WaterFogShadowFactor = 1;
	float3 RefractionTint = 1;
	float RefractionAmount = 1;
	float3 ReflectionTint = 1;
	float Reflectance;
	float3 ReflectionColor = 1;
	float3 ReflectionDir = float3( 0, 0, 1 );
	float ReflectionPower = 1;

	public void Vertex( inout WorldVertexInput v, inout Varyings coords )
	{
		coords.WorldUv = v.Position.xy * float2( 1, -1 ) * WorldPositionScale;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 world = i.Varyings.WorldUv;
		float scale = rcp( max( NormalUvScale, 0.0001 ) );
		float2 uv = world * scale;
		float2 dx = i.VaryingsDdx.WorldUv * scale, dy = i.VaryingsDdy.WorldUv * scale;
		float2 slope;
		if ( FlowNormals )
		{
			// Both river materials supply a constant flow texture.
			float2 flow = 2 * i.Sample( Flow, i.Uv ).rg - 1;
			float noise = i.SampleGrad( Noise, world * NoiseUvScale, i.VaryingsDdx.WorldUv * NoiseUvScale, i.VaryingsDdy.WorldUv * NoiseUvScale ).g;
			float phase = i.Time * FlowTimeScale / max( 2 * NormalFlowTimeIntervalInSeconds, 0.0001 ) + noise * NoiseStrength;
			float2 cycles = phase + float2( 0, 0.5 );
			float2 t = frac( cycles );
			float2 offset = floor( cycles ) * 0.311 + float2( 0, 0.5 );
			float2 scroll = flow * NormalFlowUvScrollDistance;
			float2 a = i.Sample( Normal, uv + offset.x + t.x * scroll ).ag;
			float2 b = i.Sample( Normal, uv + offset.y + t.y * scroll ).ag;
			float2 weights = pow( abs( 2 * t.yx - 1 ), NormalFlowLerpExp );
			slope = (2 * (weights.x * a + weights.y * b) - 1) * (dot( flow, flow ) + 0.1);
		}
		else slope = 2 * i.SampleGrad( Normal, uv, dx, dy ).ag - 1;
		slope *= BumpStrength;
		slope *= rsqrt( max( 1, dot( slope, slope ) ) );
		o.Normal = float3( slope, sqrt( saturate( 1 - dot( slope, slope ) ) ) );
		o.Albedo = UseFogColor ? SrgbGammaToLinear( WaterFogColor ) : 0;
		o.Roughness = 0;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float depth = saturate( (i.Position.z - lighting.ScenePosition( i.ScreenPosition.xy ).z) / max( WaterDepth, 0.0001 ) );
		if ( ForceFogOverride ) depth = lerp( ForceFogOverrideMin, ForceFogOverrideMax, depth );
		float2 bend = o.Normal.xy * (1120 * depth / max( 1, distance( i.Camera, i.Position ) ));
		float2 uv = saturate( i.ScreenUv - bend * RefractionAmount );
		float3 bank = Background.SampleLevel( ClampSampler, uv * i.FrameBufferUvScale, 0 ).rgb;
		float3 water = bank * lerp( 1, SrgbGammaToLinear( RefractionTint ), saturate( 3.5 * depth ) );

		if ( UseFogColor )
		{
			SurfaceLight light = lighting.LightMaterial( o );
			water = lerp( water, o.Albedo * lerp( i.SunColor, light.IndirectDiffuse, WaterFogShadowFactor ), depth );
		}
		float3 reflection = lighting.Environment( o.Normal, 0 );
		float4 screen = lighting.ScreenReflection( 0 );
		water += lerp( reflection, screen.rgb, screen.a ) * SrgbGammaToLinear( ReflectionTint )
			* (Reflectance * saturate( 2 * depth ) * saturate( (depth - 0.05) * 20 ));
		float highlight = pow( saturate( dot( ReflectionDir, reflect( i.View, o.Normal ) ) ), ReflectionPower );
		water += highlight * SrgbGammaToLinear( ReflectionColor ) * i.SunColor;
		if ( lighting.FogEnabled() ) water = lighting.VolumetricFog( lighting.Fog( water ) );
		return float4( water, 1 );
	}
};
