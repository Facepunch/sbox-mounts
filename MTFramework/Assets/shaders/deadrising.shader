// Dead Rising stage surfaces: the colour texture times the lightmap the game baked for it (read through the
// mesh's second uv set), times the material's lightmap scale. Drawn unlit, because the bake already holds the
// mall's lighting and s&box's lights would light it a second time. Cut-out and see-through surfaces use the
// colour texture's alpha. A material's greyscale mask adds a flat neutral sheen to the colour, under the
// same light. That is an approximation: the game most likely gates a reflection with the mask, which the mount
// does not draw; the flat sheen is calibrated on the helipad deck (a black texel the game shows mid-grey).
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Stream( Stream.SecondaryUv )]
public struct DeadRising : ISurface
{
	[Group( "Translucent" ), Feature, AlphaTest] bool UseAlphaTest;
	[Group( "Translucent" ), Feature, Blend( BlendMode.Alpha )] bool UseTranslucent;

	[Group( "Color" ), Opacity, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	[Group( "Lightmap" )] Texture2D Lightmap;
	[Group( "Lightmap" )] float3 LightmapScale = float3( 1, 1, 1 );
	[Group( "Mask" )] Texture2D Mask;
	[Group( "Mask" )] float Sheen = 0;

	/// Debugging: 1 draws the lightmap alone, to check the second uv set arrives.
	[Group( "Debug" ), Range( 0, 1 )] float ShowLightmapOnly = 0;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 color = i.Sample( Color, i.Uv );
		float3 light = i.Sample( Lightmap, i.Uv2 ).rgb * LightmapScale;
		float3 surface = color.rgb + i.Sample( Mask, i.Uv ).r * Sheen;
		float3 lit = lerp( surface * light, light, ShowLightmapOnly );
		o.Albedo = lit * i.VertexTint.rgb;
		// Opaque surfaces can store non-opacity data in the texture's
		// alpha channel, including the tunnel floor and the park's bark.
		o.Opacity = i.VertexTint.a * ((UseAlphaTest || UseTranslucent) ? color.a : 1.0);
		o.Unlit = true;
		o.Roughness = 1;
		o.Metalness = 0;
		o.Specular = false;
	}
}
