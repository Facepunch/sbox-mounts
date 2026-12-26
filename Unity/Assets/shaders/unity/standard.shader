import sbox.surface.v1;

public struct StandardVaryings
{
	public float4 Color : COLOR0;
}

[Stream( Stream.Color ), StreamWhen( Stream.SecondaryUv, UseLightmap )]
public struct Standard : ISurface
{
	typealias Varyings = StandardVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	[Feature] bool UseLightmap;
	bool Unlit;
	bool Water;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D GlossMap;
	Texture2D OcclusionMap;
	bool UseGlossMap;
	float OcclusionStrength;
	[Srgb] Texture2D Emission;
	// Unity's BC6H HDR color + BC7 directional lightmaps; sampled with the mesh's second UV set.
	Texture2D Lightmap;
	Texture2D LightmapDirection;
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState LightmapSampler;
	float LightmapScale = 1;
	float LightmapDirectional = 1;

	float4 TexCoordTransform = float4( 1, 1, 0, 0 );
	float4 MainColor = 1;
	float4 DepthColor = float4( 0, 0, 0, 1 );
	float3 EmissionColor;
	float NormalStrength;
	float Metalness;
	float Roughness = 0.5;
	float AlphaTestReference = 0.5;

	float3 SampleNormal( SurfaceInput<Varyings> i, float2 uv )
	{
		float4 packed = i.Sample( Normal, uv );
		return ComputeNormalFromRGTexture( float2( packed.r * packed.a, packed.g ) );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordTransform.xy + TexCoordTransform.zw;
		float3 strength = float3( NormalStrength, NormalStrength, 1 );
		float4 color;
		if ( Water )
		{
			// Ripples move over the world rather than the mesh, and sunlight from above shows from below.
			float2 world = i.Position.xy / 39.37;
			float3 slope = SampleNormal( i, world * 0.5 + i.Time * 0.05 ) + SampleNormal( i, world.yx * 0.35 - i.Time * 0.04 );
			o.Normal = normalize( slope * strength * float3( 1, 1, (i.Normal.z < 0) == i.FrontFace ? -1 : 1 ) );
			float facing = saturate( dot( i.View, o.Normal ) );
			color = lerp( MainColor, DepthColor, facing );
			color.a = lerp( 0.95, 0.7, facing );
		}
		else
		{
			color = i.Sample( Color, uv ) * MainColor;
			if ( Unlit ) color *= i.Varyings.Color;
			if ( NormalStrength != 0 ) o.Normal = i.ToWorld( SampleNormal( i, uv ) * strength );
		}

		float3 baked = 0;
		if ( UseLightmap )
		{
			float2 lightmapDx = ddx( i.Uv2 );
			float2 lightmapDy = ddy( i.Uv2 );
			baked = i.SampleGrad( Lightmap, i.Uv2, lightmapDx, lightmapDy, LightmapSampler ).rgb * LightmapScale;
			if ( LightmapDirectional )
			{
				// Unity's DecodeDirectionalLightmap: directionality is packed in alpha as
				// the rebalancing coefficient for the dominant baked light direction.
				float4 dir = i.SampleGrad( LightmapDirection, i.Uv2, lightmapDx, lightmapDy, LightmapSampler );
				float3 bakedNormal = NormalStrength != 0 ? o.Normal : i.Normal;
				// The direction map is in Unity's Y-up world space; convert to s&box's Z-up axes.
				float3 dirUnity = dir.rgb - 0.5;
				float3 dirWorld = float3( dirUnity.z, -dirUnity.x, dirUnity.y );
				// BONELAB's direction maps are BC7 RGB (alpha is always 1), so the packed
				// alpha rebalancing coefficient is unavailable. Keep the half-Lambert term
				// within [0, 1] so directionality only attenuates the HDR baked radiance
				// instead of amplifying bright lightmap spots or subtracting light.
				float halfLambert = saturate( dot( normalize( bakedNormal ), dirWorld ) + 0.5 );
				baked *= halfLambert / max( 0.25, dir.a );
			}
		}

		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent || Additive ? color.a : 1);
		o.AlphaTestReference = AlphaTestReference;
		o.Metalness = Unlit ? 0 : Metalness;
		o.Roughness = Roughness;
		if ( UseGlossMap )
		{
			float4 gloss = i.Sample( GlossMap, uv );
			o.Metalness *= gloss.r;
			o.Roughness = 1 - (1 - Roughness) * gloss.a;
		}
		if ( OcclusionStrength != 0 )
			o.AmbientOcclusion = lerp( 1.0, i.Sample( OcclusionMap, uv ).g, OcclusionStrength );
		o.Emission = i.Sample( Emission, uv ).rgb * EmissionColor;
		if ( UseLightmap )
		{
			// Baked incoming light is added on top of the material's own emission; the
			// surface stays lit so realtime non-baked lights (such as a sun) still apply.
			o.Emission += color.rgb * i.VertexTint.rgb * baked;
		}
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
