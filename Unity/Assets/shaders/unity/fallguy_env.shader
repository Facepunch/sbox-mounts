import sbox.surface.v1;

public struct FallGuyEnvVaryings
{
	public float4 Color : COLOR0;
	public float2 Uv3 : TEXCOORD2;
}

[Stream( Stream.Color )]
public struct FallGuyEnv : ISurface
{
	typealias Varyings = FallGuyEnvVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;
	bool Water;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	float ColorUV;
	Texture2D Normal;
	float NormalUV;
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

	bool UseMetallicRoughness;
	Texture2D MetallicRoughness;
	bool UseMetallicSmoothness;
	Texture2D MetallicSmoothness;
	float MetalUV;
	float Metalness;
	float Roughness = 0.5;
	float AlphaTestReference = 0.5;

	// Alternation
	bool Alternating;
	bool HasBetween;
	float TransitionSpeed;
	[Srgb] Texture2D BetweenColor;
	Texture2D BetweenNormal;
	Texture2D BetweenMetallicRoughness;
	[Srgb] Texture2D AltColor;
	Texture2D AltNormal;
	Texture2D AltMetallicRoughness;

	// Env scrolling (conveyors)
	float2 ScrollSpeed;
	float2 StartOffset;
	bool Reversible;

	// Translucent Elements (Stub)
	bool IsHolowall;
	bool IsZone;

	float BetweenWidth = 0.5;

	float BetweenWeight( float t )
	{
		if ( !Alternating || !HasBetween ) return 0;
		return saturate( (t - (0.5 - BetweenWidth)) / BetweenWidth );
	}

	float AltWeight( float t )
	{
		if ( !Alternating ) return 0;
		if ( HasBetween ) return saturate( (t - 0.5) / BetweenWidth );
		return saturate( (t - (0.5 - BetweenWidth)) / (BetweenWidth * 2) );
	}

	float4 SampleColor( SurfaceInput<Varyings> i, float2 uv, float t )
	{
		float4 c = i.Sample( Color, uv );
		if ( Alternating )
		{
			c = lerp( c, i.Sample( BetweenColor, uv ), BetweenWeight( t ) );
			c = lerp( c, i.Sample( AltColor, uv ), AltWeight( t ) );
		}
		return c;
	}

	float3 SampleNormal( SurfaceInput<Varyings> i, float2 uv, float t )
	{
		float4 packed = i.Sample( Normal, uv );
		if ( Alternating )
		{
			packed = lerp( packed, i.Sample( BetweenNormal, uv ), BetweenWeight( t ) );
			packed = lerp( packed, i.Sample( AltNormal, uv ), AltWeight( t ) );
		}
		return ComputeNormalFromRGTexture( float2( packed.r * packed.a, packed.g ) );
	}

	float2 PickUV( float2 uv, float2 uv2, float2 uv3, float uvChoice )
	{
		switch( int(uvChoice) )
		{
			case 1:
				return uv2;
			case 2:
				return uv3;
			default:
				return uv;
		}
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float t = 1 - abs( frac( i.Time * TransitionSpeed ) * 2 - 1 );
		float2 scroll = frac( StartOffset + i.Time * ScrollSpeed );

		float2 uv = i.Uv * TexCoordTransform.xy + TexCoordTransform.zw + scroll;
		float2 uv2 = i.Uv2 * TexCoordTransform.xy + TexCoordTransform.zw;
		float2 uv3 = i.Varyings.Uv3 * TexCoordTransform.xy + TexCoordTransform.zw;

		float3 strength = float3( NormalStrength, NormalStrength, 1 );
		float4 color;
		if ( Water )
		{
			// Ripples move over the world rather than the mesh, and sunlight from above shows from below.
			float2 world = i.Position.xy / 39.37;
			float3 slope = SampleNormal( i, world * 0.5 + i.Time * 0.05, t ) + SampleNormal( i, world.yx * 0.35 - i.Time * 0.04, t );
			o.Normal = normalize( slope * strength * float3( 1, 1, (i.Normal.z < 0) == i.FrontFace ? -1 : 1 ) );
			float facing = saturate( dot( i.View, o.Normal ) );
			color = lerp( MainColor, DepthColor, facing );
			color.a = lerp( 0.95, 0.7, facing );
		}
		else
		{
			color = SampleColor( i, PickUV( uv, uv2, uv3, ColorUV ), t ) * MainColor;
			if ( Unlit ) color *= i.Varyings.Color;
			if ( NormalStrength != 0 ) o.Normal = i.ToWorld( SampleNormal( i, PickUV( uv, uv2, uv3, NormalUV ), t ) * strength );
		}

		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent || Additive ? color.a : 1);
		o.AlphaTestReference = AlphaTestReference;
		o.Metalness = Unlit ? 0 : Metalness;
		o.Roughness = Roughness;
		if ( UseMetallicRoughness )
		{
			float4 mr = i.Sample( MetallicRoughness, PickUV( uv, uv2, uv3, MetalUV ) );
			if ( Alternating )
			{
				mr = lerp( mr, i.Sample( BetweenMetallicRoughness, PickUV( uv, uv2, uv3, MetalUV ) ), BetweenWeight( t ) );
				mr = lerp( mr, i.Sample( AltMetallicRoughness, PickUV( uv, uv2, uv3, MetalUV ) ), AltWeight( t ) );
			}
			o.Metalness = Unlit ? 0 : mr.r;
			o.Roughness = mr.g;
		}
		else if ( UseMetallicSmoothness )
		{
			float4 ms = i.Sample( MetallicSmoothness, PickUV( uv, uv2, uv3, MetalUV ) );
			o.Metalness = Unlit ? 0 : ms.r;
			o.Roughness = 1.0 - ms.g;
		}
		if ( OcclusionStrength != 0 )
			o.AmbientOcclusion = lerp( 1.0, i.Sample( OcclusionMap, uv ).g, OcclusionStrength );
		if (IsHolowall)
			o.Opacity = 0.6;
		if (IsZone)
			o.Opacity = 0;
		o.Emission = i.Sample( Emission, uv ).rgb * EmissionColor;
		o.Unlit = Unlit;
		o.Additive = Additive;
	}
}
