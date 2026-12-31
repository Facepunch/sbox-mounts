import sbox.surface.v1;

// cl_init.lua draws depth before blending the black silhouette. Sample the
// same background for every piece so overlapping parts never darken it twice.
[VertexLayout( VertexLayout.Common ), Translucent, DepthWrite,
 ShaderFlag( "translucent" ), ShaderFlag( "bWantsFBCopyTexture" )]
public struct DescentCloakSurface : ISurface
{
 [Engine( EngineResource.FrameBufferCopy )] Texture2D Background;
 [Sampler( Filter.Point, Address.Clamp )] SamplerState ScreenSampler;

 public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
 {
  o.Albedo = Background.SampleLevel( ScreenSampler, i.ScreenUv * i.FrameBufferUvScale, 0 ).rgb * (1 - i.VertexTint.a);
  o.Unlit = true;
  o.Opacity = 1;
 }
}
