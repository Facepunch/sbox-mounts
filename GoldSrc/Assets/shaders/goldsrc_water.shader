import sbox.surface.v1;

[Blend( BlendMode.Alpha ), NoDepthWrite]
public struct GoldSrcWater : ISurface
{
	[Srgb, Input( Inputs.Color, "Color", 0, 0 ), InputSpace( Inputs.Color, ColorSpace.Srgb ),
	 Suffix( Inputs.Color, "_color" ), InputDefault( Inputs.Color, 1, 1, 1, 1 ),
	 Pack( TextureFormat.DXT5 ), Channel( Mask.RGBA, Inputs.Color )] Texture2D Color;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState WaterSampler;
	[ParameterKey( "g_flAlpha" )] float Alpha = 1;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 warp = i.Uv.yx + 0.0625 * ( 1 + sin( ( i.Time * 0.33333 + i.Uv ) * 6.2831853 ) );
		o.Albedo = 0;
		o.Emission = i.Sample( Color, warp, WaterSampler ).rgb;
		o.Opacity = Alpha;
		o.Roughness = 1;
	}
}
