import sbox.surface.v1;

// Assetto Corsa grass/foliage material with alpha-to-coverage output: coverage is the
// remapped diffuse alpha, so MSAA sample counts thin distant blades by coverage
// fraction instead of the standard shader's hard cutout (solid fences at distance)
// or anti-aliased edge (translucent solids). Reference matches AC's ksAlphaRef.
public struct AssettoCorsaGrass : ISurface
{
	[Srgb, Input( Inputs.Color, "Color", 0, 0 ), InputSpace( Inputs.Color, ColorSpace.Srgb ),
	 Suffix( Inputs.Color, "_color" ), InputDefault( Inputs.Color, 1, 1, 1, 1 ),
	 Pack( TextureFormat.DXT5 ), Channel( Mask.RGB, Inputs.Color )] Texture2D Color;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState GrassSampler;
	[ParameterKey( "g_flAlphaTestReference" )] float AlphaTestReference = 0.5;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 col = i.Sample( Color, i.Uv, GrassSampler );
		o.Albedo = col.rgb;
		o.Opacity = 1.0;
		o.Roughness = 1.0;
		o.Coverage = saturate( (col.a - AlphaTestReference) / max( 1.0 - AlphaTestReference, 0.01 ) );
	}
}
