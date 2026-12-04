import sbox.surface.v1;

[Stream( Stream.SecondaryUv )]
public struct ShatteredGlass : ISurface
{
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;
	[Srgb, Input( Inputs.Glass, "Glass", 0, 0 ), InputSpace( Inputs.Glass, ColorSpace.Srgb ), Suffix( Inputs.Glass, "_color" ),
	 Pack( TextureFormat.DXT5 ), Channel( Mask.RGBA, Inputs.Glass )] Texture2D Color;
	[Srgb, Input( Inputs.Edge, "Glass", 0, 10 ), InputSpace( Inputs.Edge, ColorSpace.Srgb ), Suffix( Inputs.Edge, "_edge" ),
	 Pack( TextureFormat.DXT5 ), Channel( Mask.RGBA, Inputs.Edge )] Texture2D Edge;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 glass = i.Sample( Color, i.Uv ) * i.Sample( Edge, i.Uv2 );
		o.Albedo = glass.rgb;
		o.Opacity = glass.a;
		o.Roughness = 0.12;
	}
}
