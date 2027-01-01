import sbox.surface.v1;

public struct StandardVaryings
{
	public float4 Color : COLOR0;
}

[Stream( Stream.Color )]
public struct FallGuy : ISurface
{
	typealias Varyings = StandardVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;
	bool Water;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D GlossMap;
	Texture2D OcclusionMap;
	bool UseGlossMap;
	float OcclusionStrength;
	[Srgb] Texture2D Emission;

	float4 TexCoordTransform = float4( 1, 1, 0, 0 );
	float4 MainColor = 1;
	float4 DepthColor = float4( 0, 0, 0, 1 );
	float3 EmissionColor;
	float NormalStrength;
	Texture2D MetallicRoughness;
	bool UseMetallicRoughness;
	float Metalness;
	float Roughness = 0.5;
	float AlphaTestReference = 0.5;

	[Feature] bool UseMasks;

	Texture2D HideMaskUpper;
	Texture2D HideMaskLower;
	Texture2D PatternMask;
	Texture2D FaceEyesMask;

	float4 BodyPrimary = float4(1, 0.216, 0.886, 1);
	float4 BodyAccent = float4(0.216, 0.576, 1, 1);
	float4 FaceplateColor = 1;
	float4 EyeColor = 0;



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
		if ( UseMetallicRoughness )
		{
			float4 mr = i.Sample( MetallicRoughness, uv );
			o.Metalness = Unlit ? 0 : mr.r;
			o.Roughness = (1.0 - mr.g); // flip to (1.0 - mr.g) if shiny/matte looks backwards
		}
		if ( OcclusionStrength != 0 )
			o.AmbientOcclusion = lerp( 1.0, i.Sample( OcclusionMap, uv ).g, OcclusionStrength );
		float hide = 1;
		if ( UseMasks )
		{
			float hideUpper = 1.0 - i.Sample( HideMaskUpper, uv ).r;
			float hideLower = 1.0 - i.Sample( HideMaskLower, uv ).r;
			hide = hideUpper * hideLower;

			float3 base = color.rgb;
			float4 packedMask = i.Sample( FaceEyesMask, uv );
			float m1Accent = i.Sample( PatternMask, uv ).r;

			color.rgb = lerp( color.rgb, base * BodyPrimary.rgb, packedMask.b );
			color.rgb = lerp( color.rgb, base * BodyAccent.rgb, m1Accent );
			color.rgb = lerp( color.rgb, base * EyeColor.rgb, packedMask.r );
			color.rgb = lerp( color.rgb, base * FaceplateColor.rgb, packedMask.g );
			o.Albedo = color.rgb;

		}

		o.Emission = i.Sample( Emission, uv ).rgb * EmissionColor;
		o.Opacity = i.VertexTint.a * hide * (AlphaTest || Translucent || Additive ? color.a : 1);
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
