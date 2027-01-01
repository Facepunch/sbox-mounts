import sbox.surface.v1;

public struct StandardVaryings
{
	public float4 Color : COLOR0;
}

[Stream( Stream.Color )]
public struct Standard : ISurface
{
	typealias Varyings = StandardVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;
	bool Water;
	bool AdditiveIgnoresAlpha; // Blend One One adds the whole colour

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D GlossMap;
	Texture2D OcclusionMap;
	bool UseGlossMap;
	float OcclusionStrength;
	[Srgb] Texture2D Emission;
	Texture2D Mask; // HDRP: metalness, occlusion, detail mask and smoothness
	bool HasMask;
	// Or each in its own map, read from red: Autodesk Interactive's roughness (not smoothness) and metalness
	Texture2D RoughnessMap;
	Texture2D MetalnessMap;
	bool HasRoughnessMap;
	bool HasMetalnessMap;
	// Unity decodes each texture by its own colour space, so a mask may have been saved as a colour, or a colour as data
	bool ColorLinear;
	bool EmissionLinear;
	bool NormalSrgb;
	bool MaskSrgb;
	bool GlossMapSrgb;
	bool OcclusionMapSrgb;
	bool RoughnessMapSrgb;
	bool MetalnessMapSrgb;

	float4 TexCoordTransform = float4( 1, 1, 0, 0 );
	float4 MainColor = 1;
	float4 DepthColor = float4( 0, 0, 0, 1 );
	float3 EmissionColor;
	float NormalStrength;
	float Metalness;
	float Roughness = 0.5;
	float AlphaTestReference = 0.5;
	float4 MaskRemap = float4( 0, 1, 0, 1 ); // metalness and smoothness ranges that the mask spans
	float2 OcclusionRemap = float2( 0, 1 );

	// Soft body vertex animation (VertexAnimation.cs): world offsets in inches and world normals, a column a vertex, found
	// by the second uv packed into its colour, and a row a frame
	bool Vat;
	Texture2D VatOffset;
	Texture2D VatNormal;
	float4 VatFrames = float4( 1, 0, 0, -1 ); // frame count, wraps a second, start time, frame shown (-1 to play)
	bool VatInterpolate;
	[Sampler( Filter.Point, Address.Wrap )] SamplerState VatSampler;

	static float4 Decoded( float4 texel, bool srgb ) { return srgb ? float4( SrgbGammaToLinear( texel.rgb ), texel.a ) : texel; }
	static float4 Undecoded( float4 texel, bool linear ) { return linear ? float4( SrgbLinearToGamma( texel.rgb ), texel.a ) : texel; }

	float3 SampleNormal( SurfaceInput<Varyings> i, float2 uv )
	{
		return UnpackNormal( Decoded( i.Sample( Normal, uv ), NormalSrgb ) );
	}

	static float3 UnpackNormal( float4 packed )
	{
		return ComputeNormalFromRGTexture( float2( packed.r * packed.a, packed.g ) );
	}

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		if ( !Vat ) return;
		// Labs' frames: each a row further back from the vertex's own, blended into the next
		float4 packed = round( values.Color * 255 );
		float2 lookup = float2( packed.r * 256 + packed.g, packed.b * 256 + packed.a ) / 65535;
		values.Color = 1;
		float frames = VatFrames.x;
		float time = frac( (v.Time - VatFrames.z) * VatFrames.y ) * frames;
		float frame = VatFrames.w < 0 ? floor( time ) + 1 : VatFrames.w;
		float2 a = float2( lookup.x, lookup.y - frac( (frame - 1) / frames ) );
		float2 b = float2( lookup.x, lookup.y - frac( frame / frames ) );
		float blend = VatInterpolate && VatFrames.w < 0 ? frac( time ) : 0;
		v.Position += lerp( VatOffset.SampleLevel( VatSampler, a, 0 ).xyz, VatOffset.SampleLevel( VatSampler, b, 0 ).xyz, blend );
		v.Normal = normalize( lerp( VatNormal.SampleLevel( VatSampler, a, 0 ).xyz, VatNormal.SampleLevel( VatSampler, b, 0 ).xyz, blend ) );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordTransform.xy + TexCoordTransform.zw;
		float3 strength = float3( NormalStrength, NormalStrength, 1 );
		float4 color;
		o.Metalness = Unlit ? 0 : Metalness;
		o.Roughness = Roughness;
		if ( UseGlossMap )
		{
			float4 gloss = Decoded( i.Sample( GlossMap, uv ), GlossMapSrgb );
			o.Metalness *= gloss.r;
			o.Roughness = 1 - (1 - Roughness) * gloss.a;
		}
		if ( OcclusionStrength != 0 )
			o.AmbientOcclusion = lerp( 1.0, Decoded( i.Sample( OcclusionMap, uv ), OcclusionMapSrgb ).g, OcclusionStrength );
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
			color = Undecoded( i.Sample( Color, uv ), ColorLinear ) * MainColor;
			float3 normal = NormalStrength != 0 ? SampleNormal( i, uv ) * strength : float3( 0, 0, 1 );
			float4 mask = HasMask ? Decoded( i.Sample( Mask, uv ), MaskSrgb ) : 0;
			if ( Unlit ) color *= i.Varyings.Color;
			if ( NormalStrength != 0 ) o.Normal = i.ToWorld( normal );
			if ( HasMask && !Unlit )
			{
				o.Metalness = lerp( MaskRemap.x, MaskRemap.y, mask.r );
				o.AmbientOcclusion = lerp( OcclusionRemap.x, OcclusionRemap.y, mask.g );
				o.Roughness = 1 - lerp( MaskRemap.z, MaskRemap.w, mask.a );
			}
			if ( HasRoughnessMap ) o.Roughness = Decoded( i.Sample( RoughnessMap, uv ), RoughnessMapSrgb ).r;
			if ( HasMetalnessMap && !Unlit ) o.Metalness = Decoded( i.Sample( MetalnessMap, uv ), MetalnessMapSrgb ).r;
		}

		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent || Additive ? color.a : 1);
		// Unity's additive blending scales what's added by its alpha, which is how a material at zero alpha disappears.
		if ( Additive && !AdditiveIgnoresAlpha ) o.Albedo *= o.Opacity;
		o.AlphaTestReference = AlphaTestReference;
		// Unity's occlusion only darkens indirect light.
		o.AmbientOcclusionDirectSpecular = 0;
		o.Emission = Undecoded( i.Sample( Emission, uv ), EmissionLinear ).rgb * EmissionColor;
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
