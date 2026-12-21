import sbox.surface.v1;

[VertexLayout( VertexLayout.Common ), ShaderFlagIf( "translucent", "AdditiveBlendOverAlpha" )]
public struct Monitor : ISurface
{
	[Srgb] Texture2D Color;
	Texture2D ScanlineDistortion;
	Texture2D VSyncControl;
	Texture2D HorizontalJitter;
	Texture2D Scanlines;
	Texture2D Vignette;
	Texture2D FilmGrain;
	Texture2D ContrastControl;
	Texture2D SpecularDirt;
	Texture2D SpecularDistortion;

	float2 TexCoordScale = 1;
	float TexCoordOffsetU;
	float TexCoordOffsetV;
	float2 ScanlineTextureOffset;
	float3 ColorTint = 1;
	float TintScale = 1;
	float FilmGrainStrength = 0.5;
	float VSYNCJumpScale = 0.25;
	float RedShift = 1;
	float GreenShift = 0.92;
	float BlueShift = 1.23;
	float JitterSpeed = 1.7;
	float ReflectionStrength = 10;
	float SpecularRoughness = 0.35;

	[Feature] bool TextureAnimation;
	[Feature, Range( 0, 2 )] int TextureAnimationMode;
	float2 AnimationGrid = 1;
	int NumAnimationCells = 1;
	float AnimationTimePerFrame = 0.1;
	float AnimationTimeOffset;
	float AnimationFrame;
	[Feature, Blend( BlendMode.Premultiplied )] bool AdditiveBlendOverAlpha;
	float AlphaOutputMinimum;
	float AlphaOutputMaximum = 1;
	[Feature, TwoSided] bool RenderBackfaces;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 glassUv = i.Uv;
		float2 screenUv = glassUv + (i.Sample( ScanlineDistortion, glassUv ).xy * 2 - 1) * 0.4;
		float2 pictureUv = screenUv * TexCoordScale + float2( TexCoordOffsetU, TexCoordOffsetV );
		if ( TextureAnimation )
		{
			uint2 grid = max( uint2( AnimationGrid ), 1u );
			uint count = max( NumAnimationCells, 1 );
			uint frame = uint( AnimationFrame );
			if ( TextureAnimationMode == 0 )
				frame = uint( (i.Time + AnimationTimeOffset) / max( AnimationTimePerFrame, 0.0001 ) ) % count;
			else if ( TextureAnimationMode == 1 )
				frame = uint( frac( sin( dot( float(frame).xx, float2(12.9898, 78.233) ) ) * 43758.546875 ) * count );
			pictureUv = (screenUv + float2( frame % grid.x, frame / grid.x )) / float2( grid );
		}

		float jump = (i.Sample( VSyncControl, float2( i.Time * 0.25 + screenUv.y * 0.02, 0 ) ).g - 0.5) * VSYNCJumpScale;
		pictureUv += jump * (1 + jump);
		float3 picture;
		if ( RedShift == 0 && GreenShift == 0 && BlueShift == 0 )
			picture = i.Sample( Color, pictureUv ).rgb;
		else
		{
			float phase = i.Time * JitterSpeed + screenUv.y * 2;
			float3 jitter = float3( i.Sample( HorizontalJitter, float2( phase, 0.125 ) ).g - 1,
				i.Sample( HorizontalJitter, float2( phase, 0.375 ) ).g,
				i.Sample( HorizontalJitter, float2( phase, 0.625 ) ).g + 1 );
			float3 shift = float3( RedShift, GreenShift, BlueShift ) * jitter * (0.01 * (1 + jump));
			picture = float3( i.Sample( Color, pictureUv + shift.r ).r,
				i.Sample( Color, pictureUv + shift.g ).g, i.Sample( Color, pictureUv + shift.b ).b );
		}

		float scan = i.Sample( Scanlines, screenUv + ScanlineTextureOffset ).g;
		float edge = i.Sample( Vignette, glassUv ).g;
		float grain = i.Sample( FilmGrain, screenUv + i.Time * float2( 19.2, 7.1 ) ).g;
		float contrast = i.Sample( ContrastControl, float2( i.Time, 0 ) ).g;
		o.Albedo = 0;
		o.Emission = picture * ColorTint * TintScale * scan * (AdditiveBlendOverAlpha ? 1 : edge) * (0.5 + grain * FilmGrainStrength * contrast);
		o.Normal = i.NormalFromMap( i.Sample( SpecularDistortion, glassUv ).rgb );
		o.Roughness = SpecularRoughness;
		o.SpecularScale = i.Sample( SpecularDirt, glassUv ).g * ReflectionStrength;
		o.Opacity = AdditiveBlendOverAlpha ? edge : 1;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float3 color = lighting.LightMaterial( o ).Color( o );
		float alpha = 1;
		if ( AdditiveBlendOverAlpha )
		{
			float luminance = dot( color, float3( 0.2125, 0.7154, 0.0721 ) );
			alpha = o.Opacity * (1 - lerp( AlphaOutputMinimum, AlphaOutputMaximum, luminance ));
			color *= o.Opacity;
		}
		if ( lighting.FogEnabled() )
			color = lighting.VolumetricFog( lighting.Fog( color ) );
		return float4( color, alpha );
	}
}
