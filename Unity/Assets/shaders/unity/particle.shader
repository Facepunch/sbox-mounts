import sbox.surface.v1;

// Unity's particles, drawn by the mount's particle systems: the texture by the material's tint and each particle's colour
// (its vertex colour), unlit, fading where it meets what's behind it.

public struct UnityParticleVaryings
{
	public float4 Color : COLOR0;
}

[Stream( Stream.Color )]
public struct UnityParticle : ISurface
{
	typealias Varyings = UnityParticleVaryings;

	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	[Feature, Blend( BlendMode.Premultiplied )] bool Premultiplied;
	[Feature, AlphaTest] bool AlphaTest;
	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	bool ColorLinear; // saved as data, which the game reads as it is
	float4 MainColor = 1;
	float3 EmissionColor;
	float AlphaTestReference = 0.5;
	// How far behind a particle the scene has to be, in inches, before it shows at full strength (0 for no fade)
	float SoftDistance;
	bool Fogged = true;

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 texel = i.Sample( Color, i.Uv );
		if ( ColorLinear ) texel.rgb = SrgbLinearToGamma( texel.rgb );
		float4 color = texel * MainColor * i.Varyings.Color;
		o.Albedo = color.rgb;
		o.Opacity = color.a;
		o.Emission = EmissionColor * color.a;
		o.AlphaTestReference = AlphaTestReference;
		o.Metalness = 0;
		o.Unlit = true;
		o.Additive = Additive;
		o.Fog = Fogged;
		o.ScreenReflections = false;
	}

	// Unlit, as the engine shades it, with the fade: only the lighting service finds the scene behind a pixel, as the input's
	// ScenePosition takes the depth buffer the wrong way around.
	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float3 color = o.Albedo + o.Emission;
		float fade = 1;
		if ( SoftDistance > 0 )
			fade = saturate( dot( lighting.ScenePosition( i.ScreenPosition.xy - i.ViewportOffset ) - i.Position, i.CameraDirection ) / SoftDistance );
		if ( Premultiplied ) color *= fade;
		float alpha = o.Opacity * fade;
		if ( !Fogged ) return float4( color, alpha );
		float3 fog = FogOver( lighting, 0 );
		float3 through = FogOver( lighting, 1 ) - fog;
		// Fog thins an additive particle, rather than adding its own colour, and only covers as much of a premultiplied one as is there.
		if ( Additive ) return float4( color, alpha * through.g );
		if ( Premultiplied ) return float4( color * through + fog * alpha, alpha );
		return float4( FogOver( lighting, color ), alpha );
	}

	static float3 FogOver<L : ISurfaceLighting>( L lighting, float3 color )
	{
		return lighting.VolumetricFog( lighting.FogEnabled() ? lighting.Fog( color ) : color );
	}
}
