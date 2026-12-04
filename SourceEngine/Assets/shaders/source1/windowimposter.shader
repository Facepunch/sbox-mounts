import sbox.surface.v1;

[ShaderFlag( "DoNotCastShadows" )]
public struct WindowImposter : ISurface
{
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, TwoSided] bool RenderBackfaces;

	[Srgb, Input( Inputs.Environment, "Source 1", 0, 0 ), InputSpace( Inputs.Environment, ColorSpace.Srgb ), Suffix( Inputs.Environment, "_cube" ),
	 InputDefault( Inputs.Environment, 0, 0, 0, 1 ), Pack( TextureFormat.RGBA8888 ), Channel( Mask.RGBA, Inputs.Environment )]
	TextureCube EnvCube;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Albedo = i.Sample( EnvCube, -i.View ).rgb * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a;
		o.Unlit = true;
	}
}
