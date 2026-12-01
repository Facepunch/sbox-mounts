namespace Source1;

[Category( "Source 1" )]
public sealed class SourceParticleSelfBlend : ParticleController
{
	[Property] public float Weight { get; set; }

	protected override void OnAfterStep( float delta )
	{
		// SpriteCard adds a fraction of the same premultiplied color. Apply it after color and alpha have been evaluated.
		foreach ( var p in ParticleEffect.Particles )
		{
			var alpha = (p.Alpha * p.Color.a).Clamp( 0, 1 );
			p.Color *= new Color( 1 + Weight * alpha, 1 );
		}
	}
}
