// Titanfall 2 diegetic weapon RUI screen overlay (AmmoCounter): premultiplied unlit, no depth test.
import sbox.surface.v1;

[Translucent, NoDepthTest, NoDepthWrite, TwoSided, Blend( BlendMode.Premultiplied ),
	ShaderFlag( "translucent" ), ShaderFlag( "DoNotCastShadows" ),
	VertexLayout( VertexLayout.Standard )]
public struct R2Rui : ISurface
{
	[Sampler( Filter.Trilinear, Address.Clamp )] SamplerState ClampSampler;
	[Srgb] Texture2D Color;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 sampled = i.Sample( Color, i.Uv, ClampSampler );
		o.Albedo = 0;
		o.Emission = sampled.rgb;
		o.Opacity = sampled.a;
		o.Unlit = true;
		o.Fog = false;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		return float4( o.Emission, o.Opacity );
	}
}
