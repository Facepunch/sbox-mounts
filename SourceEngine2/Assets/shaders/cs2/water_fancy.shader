import sbox.surface.v1;
#include "sbox/math.slangh"

public struct BlendPaint
{
	public float4 Weights : TEXCOORD4;
}

struct WaterLayers
{
	float FoamAmount;
	float Foam;
	float4 Debris;
	float DebrisCoverage;
	float DebrisMask;
	float Submergence;
	float FogStrength;
	float DistanceEffect;
	float2 RefractionUv;
}

[VertexLayout( VertexLayout.Common ), Stream( Stream.VertexPaintBlend ), Translucent, NoDepthWrite,
	ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct FancyWater : ISurface
{
	typealias Varyings = BlendPaint;

	Texture2D WavesNormalHeight;
	Texture2D Foam;
	[Srgb] Texture2D Debris;
	Texture2D DebrisNormal;
	int TextureAddressModeU;
	int TextureAddressModeV;
	[Sampler( Filter.Anisotropic, Address.Border, 8 )] SamplerState BorderSampler;
	TextureCube LowEndCubeMap;
	[Attribute( "WaterDetailLevel" )] int WaterDetailLevel = 2;
	[Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
	[Attribute( "DepthChainDownsample" )] Texture2D SceneDepth;
	[Attribute( "BlueNoise" )] Texture2D BlueNoise;
	[Attribute( "CS2WaterEffects" )] Texture2D WaterEffects;
	[Attribute( "CS2WaterEffectsActive" )] bool WaterEffectsActive;
	[Sampler( Filter.Bilinear, Address.Clamp )] SamplerState ClampSampler;
	[Feature] bool Refraction;
	[Feature] bool BlurRefraction;
	float RefractSampleOffset = 2;
	float RefractChromaticSeparation = 0.5;
	[Feature] bool Caustics;
	[Feature] bool InteractionEffects;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState WaveSampler;
	float CausticDepthFallOffDistance = 100;
	float CausticDistortion = 0.5;
	float CausticSharpness = 0.5;
	float CausticShadowCutOff = 0.2;
	float CausticUVScaleMultiple = 2.5;
	float CausticsStrength = 40;
	float3 CausticsTint = 0.5;
	bool UseTriplanarCaustics;
	[Feature, Range( 0, 2 )] int ReflectionType;
	float FresnelExponent = 5;
	float EnvironmentMapBrightness = 1;
	float LowEndCubeMapIntensity = 1;
	float SSRBrightness = 1;
	int SSRMaxForwardSteps = 20;
	float SSRStepSize = 0.1;
	float SSRMaxThickness = 4;
	float SSRSampleJitter = 0.02;
	float SSRBoost;
	float SSRBoostThreshold = 1;
	int WaveIterations = 3;
	float2 WaveScale = 15;
	float WaterInitialDirection = 1.5;
	float WaterPlaneOffset;
	float WavesSpeed = 1;
	float WavesSharpness = 0.5;
	float WavesPhaseOffset = 0.4;
	float WavesNormalStrength = 1;
	float WavesNormalJitter = 0.1;
	float ReflectionDistanceEffect = 0.5;
	float SkyBoxScale = 16;
	float SkyBoxFadeRange = 0.05;
	float2 MapUVMin = float2( -10272, -10199 );
	float2 MapUVMax = 10241;
	float WavesHeightOffset = 1;
	float LowFreqWeight = 0.5;
	float MedFreqWeight = 0.5;
	float HighFreqWeight = 0.5;
	float WaterRoughnessMin = 0.25;
	float WaterRoughnessMax = 1;
	float Glossiness = 0.75;
	float Reflectance = 0.2;
	float DebrisReflectance = 0.1;
	float DebrisOilyness = 0.1;
	float FoamMin;
	float FoamMax = 1;
	float FoamScale = 1;
	float FoamWobble = 1;
	float WaterEffectFoamStrength = 1;
	float WaterEffectCausticStrength = 1;
	float WaterEffectSiltStrength = 1;
	float WaterEffectsRippleStrength = 1;
	float WaterEffectDisturbanceStrength = 1;
	float3 FoamColor = 0.7;
	float DebrisMin;
	float DebrisMax = 1;
	float DebrisScale = 1;
	float DebrisWobble = 1;
	float DebrisEdgeSharpness = 10;
	float DebrisNormalStrength = 1;
	float3 DebrisTint = 0.7;
	bool FogEnabled = true;
	float WaterFogStrength = 0.5;
	float WaterFogShadowStrength = 0.5;
	float3 WaterFogColor = 0.5;
	float WaterDecayStrength = 8;
	float3 WaterDecayColor = 1;
	float WaterMaxDepth = 100;
	float EdgeHardness = 10;
	float RefractionLimit = 0.1;
	float UnderwaterDarkening = 0.6;

	float3 ReadWaterEffects( float2 uv )
	{
		float3 effects = WaterEffects.SampleLevel( ClampSampler, uv, 0 ).rgb - 0.5;
		return float3( effects.r, saturate( effects.gb * 2 ) );
	}

	float3 WaterEffectsAtSurface( SurfaceInput<Varyings> i )
	{
		if ( i.Skybox || !InteractionEffects || !WaterEffectsActive || !i.FrontFace ) return 0;
		return ReadWaterEffects( i.ScreenUv );
	}

	void WaterEffectNormals<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, float3 effects, out float2 ripple, out float2 foamSlope, out float2 siltOffset )
	{
		ripple = 0;
		foamSlope = 0;
		siltOffset = 0;
		if ( i.Skybox || !InteractionEffects || !WaterEffectsActive || !i.FrontFace ) return;
		if ( effects.r * WaterEffectsRippleStrength == 0 && effects.g == 0 && effects.b == 0 && i.Varyings.Weights.g == 0 && FoamMin == 0 ) return;

		// Sample along the projected world X and negative Y axes, keeping the stencil width fixed on screen.
		float4 center = lighting.ProjectPosition( i.Position );
		float4 x = lighting.ProjectPosition( i.Position + float3( 1, 0, 0 ) );
		float4 y = lighting.ProjectPosition( i.Position - float3( 0, 1, 0 ) );
		float2 dx = (x.xy / x.w - center.xy / center.w) * float2( 0.5, -0.5 );
		float2 dy = (y.xy / y.w - center.xy / center.w) * float2( 0.5, -0.5 );
		float2 scale = max( float2( length( dx ), length( dy ) ), 1e-8 );
		float3 hx = ReadWaterEffects( i.ScreenUv + dx * (0.005 / scale.x) );
		float3 hy = ReadWaterEffects( i.ScreenUv + dy * (0.005 / scale.y) );
		float2 rippleGradient = float2( effects.r - hx.r, hy.r - effects.r ) * scale / 0.0004;
		float2 foamGradient = float2( effects.g - hx.g, hy.g - effects.g ) * scale / 0.0004;
		ripple = normalize( float3( rippleGradient, 1 ) ).xy * (4 * abs( effects.r ) * WaterEffectsRippleStrength);
		foamSlope = normalize( float3( foamGradient, 1 ) ).xy;
		if ( effects.b > 0 )
		{
			float2 gradient = float2( effects.b - hx.b, hy.b - effects.b ) * scale / 0.0004;
			siltOffset = normalize( float3( gradient, 1 ) ).xy * pow( effects.b, 3.5 );
		}
	}

	float2 WaveNoise( float2 pixel )
	{
		uint width, height;
		BlueNoise.GetDimensions( width, height );
		uint2 mask = uint2( width, height ) - 1;
		return 2 * BlueNoise.Load( int3( uint2( pixel ) & mask, 0 ) ).rg - 1;
	}

	float4 SampleWaterDetail( SurfaceInput<Varyings> i, MaterialTexture2D texture, float2 uv )
	{
		if ( TextureAddressModeU == 3 && TextureAddressModeV == 3 )
			return i.Sample( texture, uv, BorderSampler );
		return i.Sample( texture, uv );
	}

	// The skybox has no underwater scene to sample. Its water uses a fixed optical depth.
	float SurfaceDepth( SurfaceInput<Varyings> i )
	{
		return i.Skybox ? 1 : max( 0, dot( i.ScenePosition - i.Position, i.CameraDirection ) ) * 0.01;
	}

	WaterLayers EvaluateWater( SurfaceInput<Varyings> i, inout SurfaceOutput o, float3 effects, float2 ripple, float2 foamSlope, float2 siltOffset, float2 noise )
	{
		WaterLayers layers;
		layers.RefractionUv = i.ScreenUv;
		float3 paint = saturate( i.Varyings.Weights.rgb );
		float amplitude = i.Skybox ? WaterRoughnessMax : lerp( WaterRoughnessMin, WaterRoughnessMax, paint.r );
		float2 viewSlope = i.View.xy / (0.25 + abs( i.View.z ));
		float2 projected = i.View.xy / max( abs( i.View.z ), 0.0001 );
		float2 baseUv = (i.Skybox ? i.Position.xy * SkyBoxScale : i.Position.xy + projected * (0.5 - WaterPlaneOffset)) / 30;
		float2 dx = ddx( baseUv ), dy = ddy( baseUv );
		float distanceEffect = 0.5 * pow( max( dot( dx, dx ), dot( dy, dy ) ), 0.1 ) * ReflectionDistanceEffect;
		float waveBias = -clamp( distanceEffect, 0, 0.5 );
		float2 scale = max( WaveScale, 0.001 );
		float angle = WaterInitialDirection;
		float height = 0;
		float2 normal = 0, phase = 0, displacement = 0;
		for ( int n = 0; n < WaveIterations; n++ )
		{
			float t = n / max( float( WaveIterations - 1 ), 1 );
			float weight = lerp( lerp( LowFreqWeight, MedFreqWeight, saturate( t * 2 ) ), HighFreqWeight * amplitude, saturate( t * 2 - 1 ) );
			float2 scroll = float2( sin( angle ), cos( angle ) ) * i.Time * WavesSpeed * 0.5 * rsqrt( scale );
			float2 uv = scroll + (baseUv + 3 * displacement + phase) / scale;
			float3 wave = WavesNormalHeight.SampleBias( WaveSampler, uv, waveBias ).rgb - 0.5;
			float2 strength = min( 1, scale.yx / scale ) * weight * 0.2;
			float heightWeight = weight * length( scale ) * 0.01;
			displacement += viewSlope * wave.b * heightWeight * WavesHeightOffset * amplitude;
			float2 shift = wave.rg * strength * WavesSharpness * WavesPhaseOffset;
			phase += shift * scale;
			if ( WaterDetailLevel > 0 )
			{
				float2 displacedUv = scroll + (baseUv + 3 * displacement + phase) / scale;
				wave = WavesNormalHeight.SampleBias( WaveSampler, displacedUv, waveBias ).rgb - 0.5;
			}
			normal += wave.rg * strength;
			height += wave.b * heightWeight;
			scale = max( scale * WavesPhaseOffset, 0.001 );
			angle += 3.5 / (n + 1);
		}

		float paintedFoam = i.Skybox ? 0 : max( 0, lerp( FoamMin, FoamMax, paint.g ) );
		float surfaceHeight = height * amplitude * 60 + effects.r * WaterEffectsRippleStrength * 12;
		float foamAmount = paintedFoam * (1 + surfaceHeight * 0.008);
		float silt = 0;
		float fogStrength = WaterFogStrength;
		if ( InteractionEffects && WaterEffectsActive && i.FrontFace )
		{
			float disturbance = saturate( (effects.g + effects.b) * WaterEffectDisturbanceStrength * 0.5 );
			foamAmount = foamAmount * (1 - disturbance) + effects.g * WaterEffectFoamStrength;
			silt = effects.b;
			if ( Refraction ) fogStrength += 2 * silt * WaterEffectSiltStrength;
		}
		float sceneDepth = SurfaceDepth( i );
		foamAmount = saturate( foamAmount );
		float motion = saturate( (sceneDepth - 0.02) * 10 );
		float2 foamUv = i.Position.xy / max( FoamScale, 0.001 );
		float2 wobble = phase * (FoamWobble * 0.05 * (1 - paintedFoam)) - siltOffset / max( FoamScale, 0.001 );
		float time = 3 * i.Time + 0.1 * sin( 0.5 * i.Time );
		float2 drift1 = float2( sin( time + i.Position.y * 0.07 ), cos( time + i.Position.x * 0.07 ) );
		float2 drift2 = float2( sin( time + i.Position.y * 0.06 ), cos( time + i.Position.x * 0.06 ) );
		float2 uv1 = foamUv + motion * (wobble + drift1 * ((0.05 + silt) * 0.03));
		float2 uv2 = foamUv.yx * 0.731 + motion * (wobble.yx * 0.731 + drift2 * ((0.05 + silt) * 0.02));
		float3 foam1 = SampleWaterDetail( i, Foam, uv1 ).rgb;
		float3 foam2 = SampleWaterDetail( i, Foam, uv2 ).rgb;
		float3 foamSample = foam2.b > foam1.b ? foam2 : foam1;
		float density = foamSample.b;
		density = saturate( density + 0.125 * sin( noise.x * 0.5 + 0.5 ) );
		float foam = 0.25 * foamAmount * density + 0.75 * saturate( foamAmount + density - 1 );
		float debrisAmount = i.Skybox ? 0 : lerp( DebrisMin, DebrisMax, paint.b );
		float siltDepth = pow( silt, 1.5 );
		float debrisScale = max( DebrisScale, 0.001 );
		float2 debrisUv = i.Position.xy / debrisScale;
		float2 drift = phase * (DebrisWobble * 0.1 * (1 - debrisAmount)) + drift1 * ((0.1 + silt) * 0.02);
		if ( silt > 0 )
		{
			float2 axis = abs( siltOffset.y ) > abs( siltOffset.x ) ? float2( 0, siltOffset.y ) : float2( siltOffset.x, 0 );
			drift -= axis * (400 / debrisScale);
			drift -= viewSlope * (0.1 * siltDepth * (1 + sin( silt * 50 ) * 4 * saturate( 0.1 - siltDepth )));
		}
		debrisUv += drift * saturate( (sceneDepth - 0.02) * 4 );
		float4 debris = Debris.SampleBias( WaveSampler, debrisUv, siltDepth * 3 );
		float debrisThreshold = 1 - debrisAmount * saturate( 1.4 - silt / lerp( 1, 0.4, debris.a ) );
		float debrisCoverage = saturate( (debris.a - debrisThreshold) * DebrisEdgeSharpness );
		float submergence = max( 0, 2 * siltDepth - (2 * debris.a - 1) );
		float debrisMask = debrisCoverage * saturate( 1 - 10 * submergence );
		foam = saturate( foam - debrisMask );
		float2 debrisNormal = (SampleWaterDetail( i, DebrisNormal, debrisUv ).rg - 0.5) * float2( 1, -1 );
		float depth = min( sceneDepth, WaterMaxDepth );
		float shallowBoost = 1 + 8 * saturate( 0.2 - depth );
		float2 waveNormal = normal * (2 * amplitude * WavesNormalStrength * (1 + distanceEffect) * shallowBoost);
		float2 surfaceNormal = lerp( waveNormal, debrisNormal * DebrisNormalStrength, debrisMask );
		surfaceNormal += (foamSample.rg - 0.5 + foamSlope * 0.5) * foam;
		surfaceNormal += ripple * (2 * (1 - saturate( debrisMask + foam )));
		surfaceNormal *= 1 + noise * WavesNormalJitter;
		o.Normal = normalize( float3( surfaceNormal, sqrt( 1 - saturate( dot( surfaceNormal, surfaceNormal ) ) ) ) );
		o.Roughness = saturate( 1 - Glossiness );
		o.SpecularScale = Reflectance / 0.04;

		if ( Refraction && !i.Skybox )
		{
			float2 offset = float2( dot( surfaceNormal, float2( -i.View.y, i.View.x ) ), dot( surfaceNormal, i.View.xy ) );
			layers.RefractionUv = saturate( i.ScreenUv + offset * min( RefractionLimit, depth ) );
		}
		layers.FoamAmount = foamAmount;
		layers.Foam = foam;
		layers.Debris = debris;
		layers.DebrisCoverage = debrisCoverage;
		layers.DebrisMask = debrisMask;
		layers.Submergence = submergence;
		layers.FogStrength = fogStrength;
		layers.DistanceEffect = distanceEffect;
		o.Opacity = 1;
		return layers;
	}

	float3 ApplyWaterFog( inout SurfaceOutput o, WaterLayers layers, float depth, float noise, float3 refracted, float projectedSilt )
	{
		float foamAmount = layers.FoamAmount + saturate( projectedSilt - 0.5 );
		float fogStrength = max( layers.FogStrength, projectedSilt );
		float3 decay = exp( (WaterDecayColor - 1) * WaterDecayStrength * depth );
		float3 foamColor = SrgbGammaToLinear( FoamColor ) * (1 + 0.5 * layers.Foam);
		float fog = 1 - exp( -depth * fogStrength ) + (foamAmount - (noise * 0.5 + 0.5) * 0.25) * 0.1;
		float3 body = lerp( SrgbGammaToLinear( WaterFogColor ), foamColor, foamAmount * 0.1 )
			* lerp( decay, 1, saturate( fogStrength * 0.04 ) );
		float3 debrisColor = layers.Debris.rgb * SrgbGammaToLinear( DebrisTint ) * (0.5 + 0.5 * layers.DebrisMask);
		o.Albedo = lerp( lerp( body * (fog * WaterFogShadowStrength), foamColor, layers.Foam ), debrisColor, saturate( layers.DebrisCoverage - layers.Submergence ) );
		float indirectWeight = fog * saturate( 1 - saturate( layers.DebrisCoverage + layers.Foam ) + layers.Submergence ) * (1 - WaterFogShadowStrength);
		float3 probeFog = body * (4 * indirectWeight);
		o.Albedo *= 1 - indirectWeight;
		if ( Refraction )
		{
			float refractedWeight = (1 - fog) * saturate( 1 - 4 * layers.Foam ) * saturate( 1 - layers.DebrisCoverage + layers.Submergence );
			o.Albedo *= 1 - refractedWeight;
			o.Emission = refracted * decay * (refractedWeight * (1 - indirectWeight));
		}
		return probeFog;
	}

	float3 RefractedColor( SurfaceInput<Varyings> i, float2 uv, float depth )
	{
		float2 scale = i.FrameBufferUvScale;
		float3 background = Background.SampleLevel( ClampSampler, uv * scale, 0 ).rgb;
		if ( BlurRefraction )
		{
			float2 stepUv = (uv - i.ScreenUv) * (RefractSampleOffset * depth);
			float radius = depth * 0.001;
			float2 offsets[4] = { float2( 0, radius ), float2( 0, -radius ), float2( radius, 0 ), float2( -radius, 0 ) };
			float3 weights[4] = { float3( 0, 0, 3 ), float3( 0, 3, 0 ), float3( 2, 2, 0 ), float3( 2, 0, 0 ) };
			background *= lerp( 1, float3( 1, 0, 2 ), RefractChromaticSeparation );
			[unroll] for ( int tap = 0; tap < 4; tap++ )
			{
				float2 sampleUv = saturate( uv + stepUv * (tap + 1) + offsets[tap] );
				background += Background.SampleLevel( ClampSampler, sampleUv * scale, 0 ).rgb
					* lerp( 1, weights[tap], RefractChromaticSeparation );
			}
			background *= 0.2;
		}
		return pow( max( background, 0 ), 1.1 ) * UnderwaterDarkening;
	}

	float3 CausticLight<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, float3 receiver, float3 background, out float projectedSilt )
	{
		projectedSilt = 0;
		float3 normal = cross( ddy( receiver ), ddx( receiver ) );
		normal *= rsqrt( max( dot( normal, normal ), 1e-12 ) );
		float3 direction = -i.SunDirection;
		if ( UseTriplanarCaustics )
		{
			float3 axis = abs( normal );
			float3 projection = axis.z > max( axis.x, axis.y ) ? float3( 0, 0, 1 )
				: axis.x > axis.y ? float3( 1, 0, 1 ) : float3( 0, 1, 1 );
			direction = lerp( direction, projection, 0.65 );
		}

		float3 surface = receiver + direction * direction.z * (i.Position.z - receiver.z);
		float depth = distance( surface, receiver );
		float relativeDepth = depth / max( CausticDepthFallOffDistance, 0.001 );
		float fade = saturate( 1 - relativeDepth );
		float luminance = dot( background, float3( 0.2125, 0.7154, 0.0721 ) );
		float visibility = saturate( (luminance - CausticShadowCutOff) * (2 + CausticShadowCutOff) )
			* saturate( depth * 0.05 ) * fade;
		if ( !UseTriplanarCaustics ) visibility *= saturate( dot( normal, direction ) );

		float sharpness = CausticSharpness * fade;
		float2 baseUv = surface.xy * (CausticUVScaleMultiple / 30);
		float2 warp = 0;
		float intensity = 0;
		float amplitude = lerp( WaterRoughnessMin, WaterRoughnessMax, saturate( i.Varyings.Weights.r ) );
		for ( int pass = 0; pass < 2; pass++ )
		{
			float2 scale = max( WaveScale, 0.001 );
			float angle = WaterInitialDirection;
			for ( int n = 0; n < 3; n++ )
			{
				float2 scroll = float2( sin( angle ), cos( angle ) ) * (i.Time * WavesSpeed * 0.5) * rsqrt( scale );
				float2 uv = (baseUv + warp) / scale + scroll;
				float3 wave = WavesNormalHeight.SampleBias( WaveSampler, uv, (1 - sharpness) * 6 ).rgb;
				if ( pass == 0 )
					warp += (wave.rg - 0.5) * (0.5 * CausticDistortion) * (1 + scale) * (0.25 + relativeDepth);
				else
				{
					float t = n * 2.0 / max( WaveIterations - 1, 1 );
					float weight = lerp( lerp( LowFreqWeight, MedFreqWeight, saturate( t ) ), HighFreqWeight * amplitude, saturate( t - 1 ) );
					intensity += pow( wave.b, sharpness * 5 ) * clamp( weight, 0.1, 0.4 ) * (1 + intensity * 2) * fade * sharpness * 2;
				}
				scale = max( scale * WavesPhaseOffset, 0.001 );
				angle += 3.5 / (n + 1);
			}
		}
		if ( InteractionEffects && WaterEffectsActive && i.FrontFace )
		{
			float4 clip = lighting.ProjectPosition( surface + float3( warp * (60 * intensity), 0 ) );
			float2 uv = clip.xy / clip.w * float2( 0.5, -0.5 ) + 0.5;
			float2 edge = uv * (1 - uv);
			float3 effects = ReadWaterEffects( uv ) * saturate( edge.x * edge.y * 40 );
			projectedSilt = luminance > CausticShadowCutOff ? effects.b : 0;
			float ripple = effects.r + effects.r / (fwidth( effects.r ) * 1000 + 0.5);
			intensity += (4 * saturate( ripple ) - 0.15 * saturate( -ripple )) * WaterEffectCausticStrength;
			intensity *= 1 - saturate( effects.g * 0.4 );
		}
		float fringe = clamp( ddx( intensity ) * 200, -1, 1 ) * saturate( 1 - intensity * 3 );
		float3 pattern = intensity * (1 + float3( 1.25, -0.25, -1 ) * fringe);
		return pow( max( pattern, 0.001 ) * 8, 2.5 ) * i.SunColor * CausticsTint * (CausticsStrength * 0.1 * visibility);
	}

	// Trace from the waves against opaque scene depth. A miss leaves the scene probe visible.
	float4 TraceWaterReflection<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting,
		float3 normal, float facing, float distanceEffect, float noise )
	{
		float pitchFade = saturate( (i.CameraDirection.z + 0.75) * 4 );
		int steps = int( min( SSRMaxForwardSteps, 200 ) * pitchFade );
		float jitter = noise * SSRSampleJitter;
		float stride = (SSRStepSize + jitter) * lerp( 20, 1, facing ) / (1 + 2 * distanceEffect);
		if ( steps <= 0 || stride <= 0 ) return 0;
		float3 direction = reflect( -i.View, normal );
		float4 clip = lighting.ProjectPosition( i.Position );
		float4 clipStep = lighting.ProjectDirection( direction );
		float depth = dot( i.Position - i.Camera, i.CameraDirection );
		float depthStep = dot( direction, i.CameraDirection );
		float2 previousUv = i.ScreenUv;
		float previousDelta = 0;

		for ( int n = 1; n <= steps; n++ )
		{
			stride *= 1.15;
			clip += clipStep * stride;
			depth += depthStep * stride;
			if ( clip.w <= 0 ) break;
			float2 uv = clip.xy / clip.w * float2( 0.5, -0.5 ) + 0.5;
			if ( any( uv < 0 ) || any( uv >= 1 ) ) break;
			float3 receiver = lighting.ScenePosition( i.ViewportOffset + uv * i.ViewportSize );
			float delta = depth - dot( receiver - i.Camera, i.CameraDirection );
			if ( delta >= 0 && delta < stride * (SSRMaxThickness + jitter) )
			{
				float blend = delta == previousDelta ? 0 : saturate( delta / (delta - previousDelta) );
				float2 hit = lerp( uv, previousUv, blend );
				float fraction = (n - blend) / steps;
				float weight = (1 - pow( fraction, 4 )) * saturate( hit.y * 8 ) * saturate( pitchFade * 2 );
				// The reflection footprint widens with distance along the ray.
				float2 uv0 = hit * i.FrameBufferUvScale - fraction / 256.0;
				float2 uv1 = hit * i.FrameBufferUvScale + 1.0 / 512.0;
				float3 color = 4 * Background.SampleLevel( ClampSampler, uv0, 0 ).rgb
					+ 2 * Background.SampleLevel( ClampSampler, float2( uv1.x, uv0.y ), 0 ).rgb
					+ 2 * Background.SampleLevel( ClampSampler, float2( uv0.x, uv1.y ), 0 ).rgb
					+ Background.SampleLevel( ClampSampler, uv1, 0 ).rgb;
				return float4( color / 9, weight );
			}
			previousUv = uv;
			previousDelta = delta;
		}
		return 0;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 noise = WaveNoise( i.ScreenPosition.xy );
		WaterLayers layers = EvaluateWater( i, o, WaterEffectsAtSurface( i ), 0, 0, 0, noise );
		float depth = SurfaceDepth( i );
		float3 refracted = Refraction && !i.Skybox ? RefractedColor( i, layers.RefractionUv, depth ) : 0;
		ApplyWaterFog( o, layers, min( WaterMaxDepth, depth ), noise.x, refracted, 0 );
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		float2 noise = WaveNoise( i.ScreenPosition.xy );
		// Only fade into the skybox where it is actually visible behind the water.
		if ( !i.Skybox && SceneDepth.Load( int3( i.ScreenPosition.xy, 0 ) ).r <= i.DepthRange.x )
		{
			float2 edge = abs( 2 * (i.Position.xy - MapUVMin) / (MapUVMax - MapUVMin) - 1 );
			float distanceToEdge = 1 - max( edge.x, edge.y );
			float coverage = SkyBoxFadeRange > 0 ? saturate( distanceToEdge / SkyBoxFadeRange ) : step( 0, distanceToEdge );
			clip( coverage - (noise.x * 0.5 + 0.5) );
		}

		if ( !i.Skybox ) i.ScenePosition = lighting.ScenePosition( i.ScreenPosition.xy );
		float3 effects = WaterEffectsAtSurface( i );
		float2 ripple, foamSlope, siltOffset;
		WaterEffectNormals( i, lighting, effects, ripple, foamSlope, siltOffset );
		WaterLayers layers = EvaluateWater( i, o, effects, ripple, foamSlope, siltOffset, noise );
		float3 bank = 0;
		float bias = 0;
		if ( !i.Skybox )
		{
			bank = Background.SampleLevel( ClampSampler, i.ScreenUv * i.FrameBufferUvScale, 0 ).rgb;
			bias = -0.03 * clamp( dot( bank, float3( 0.2125, 0.7154, 0.0721 ) ), 0, 0.4 );
		}
		float sceneDepth = SurfaceDepth( i ) + bias;
		float waterDepth = sceneDepth;
		float3 refracted = 0;
		float projectedSilt = 0;
		if ( Refraction && !i.Skybox )
		{
			// Fade distortion where the displaced sample crosses the waterline.
			float2 uv = layers.RefractionUv;
			float3 candidate = lighting.ScenePosition( i.ViewportOffset + min( uv * i.ViewportSize, i.ViewportSize - 1 ) );
			float candidateDepth = max( 0, dot( candidate - i.Position, i.CameraDirection ) ) * 0.01 + bias;
			uv = lerp( i.ScreenUv, uv, saturate( candidateDepth * 10 ) );
			float3 receiver = lighting.ScenePosition( i.ViewportOffset + min( uv * i.ViewportSize, i.ViewportSize - 1 ) );
			waterDepth = max( 0, dot( receiver - i.Position, i.CameraDirection ) ) * 0.01 + bias;
			refracted = RefractedColor( i, uv, waterDepth );
			if ( Caustics ) refracted *= 1 + CausticLight( i, lighting, receiver, refracted, projectedSilt );
		}
		waterDepth = min( WaterMaxDepth, waterDepth );
		float3 probeFog = ApplyWaterFog( o, layers, waterDepth, noise.x, refracted, projectedSilt );
		o = lighting.ApplyDecals( o );
		SurfaceLight light = lighting.LightMaterial( o );
		o.Emission += probeFog * light.IndirectDiffuse;
		float3 color;
		if ( ReflectionType > 0 )
		{
			light.IndirectSpecular = 0;
			// Water exaggerates the wave slope for probe reflections, including its tilt in view space.
			float3 viewNormal = lighting.WorldToView( float3( o.Normal.xy * 6, o.Normal.z ) );
			float3 reflectionNormal = lighting.ViewToWorld( normalize( viewNormal * float3( 1, 2, 2 ) ) );
			float reflectionRoughness = lerp( max( 0.01, o.Roughness ), 1, clamp( layers.DistanceEffect, 0, 0.35 ) );
			float3 reflection;
			if ( WaterDetailLevel == 0 )
			{
				float3 direction = reflect( -i.View, o.Normal );
				float mip = 6 * sqrt( reflectionRoughness );
				float ambient = dot( light.IndirectDiffuse, float3( 0.2125, 0.7154, 0.0721 ) );
				reflection = i.SampleLevel( LowEndCubeMap, direction, mip, WaveSampler ).rgb * (ambient * LowEndCubeMapIntensity);
			}
			else
			{
				reflection = lighting.Environment( reflectionNormal, reflectionRoughness );
			}
			reflection *= EnvironmentMapBrightness;
			float2 slope = o.Normal.xy * 3;
			float facing = saturate( dot( i.View, float3( slope, sqrt( 1 - saturate( dot( slope, slope ) ) ) ) ) );
			if ( ReflectionType == 2 && !i.Skybox )
			{
				float4 screen = TraceWaterReflection( i, lighting, reflectionNormal, facing, layers.DistanceEffect, noise.x );
				if ( SSRBoost != 0 )
				{
					float luminance = dot( screen.rgb, float3( 0.2125, 0.7154, 0.0721 ) );
					screen.rgb += normalize( screen.rgb + 0.001 ) * max( 0, luminance - SSRBoostThreshold ) * SSRBoost;
				}
				reflection = lerp( reflection, screen.rgb * SSRBrightness, saturate( screen.a ) );
			}
			float grazing = pow( 1 - facing, FresnelExponent );
			float oil = saturate( layers.Submergence * 20 ) * DebrisOilyness
				* saturate( 1 - sceneDepth * i.View.z * 5 ) / (1 + distance( i.Camera, i.Position ) * 0.005);
			float hue = frac( grazing * 20 + (layers.Debris.a - 0.5) * 8 + i.Time * 0.1 );
			reflection *= lerp( float3( 1 ), HsvToRgb( float3( hue, 1, 0.75 ) ), oil );
			float baseReflectance = lerp( Reflectance, DebrisReflectance, layers.DebrisMask );
			float visibility = 1 - saturate( layers.Foam + layers.DebrisMask ) * 0.75 - layers.Foam * 2;
			color = lerp( light.Color( o ), reflection, saturate( lerp( baseReflectance, 1, grazing ) * visibility * 1.5 ) );
		}
		else
		{
			color = light.Color( o );
		}
		if ( FogEnabled && lighting.FogEnabled() )
		{
			color = lighting.VolumetricFog( lighting.Fog( color ) );
		}
		if ( !i.Skybox )
		{
			float coverage = saturate( EdgeHardness * waterDepth + layers.Foam + 2 * layers.Debris.a - 1.5 );
			float darkening = saturate( sceneDepth * i.View.z * 60 ) / (1 + distance( i.Camera, i.Position ) * 0.002);
			color = lerp( bank * lerp( 1, 0.6, darkening ), color, coverage );
		}
		return float4( color, o.Opacity );
	}
}
