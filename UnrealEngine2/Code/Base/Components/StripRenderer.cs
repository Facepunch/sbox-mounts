using Sandbox;

namespace UnrealEngine2.Base;

public sealed class StripRenderer : Component
{
	[Property] public Material Material { get; set; }
	[Property] public ParticleEffect Effect { get; set; }
	SceneLineObject strip;

	protected override void OnPreRender()
	{
		if ( !Graphics.IsAvailable || !Effect.IsValid() ) return;
		var particles = Effect.Particles;
		if ( particles.Count < 2 )
		{
			if ( strip.IsValid() ) strip.RenderingEnabled = false;
			return;
		}
		strip ??= new SceneLineObject( Scene.SceneWorld ) { Material = Material, Opaque = false };
		strip.RenderingEnabled = true;
		strip.StartLine();
		for ( int i = 0; i < particles.Count; i++ )
		{
			var p = particles[i];
			strip.AddLinePoint( p.Position, p.Color * p.Alpha, p.Size.x, i / (float)(particles.Count - 1) );
		}
		strip.EndLine();
	}

	protected override void OnDisabled()
	{
		strip?.Delete();
		strip = null;
	}
}
