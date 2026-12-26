namespace Source1;

/// <summary>Source scales the distortion itself with vertex alpha, even on sprites without visible artwork.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleRefraction : ParticleController
{
	[Property] public ParticleSpriteRenderer Renderer { get; set; }
	[Property] public float Amount { get; set; }
	[Property] public bool Modulate { get; set; }

	protected override void OnAfterStep( float delta )
	{
		var particles = ParticleEffect.Particles;
		if ( particles.Count == 0 || !Renderer.IsValid() ) return;

		// Source uses screen UVs. The sprite renderer takes pixels and shares one strength across the batch.
		var strength = Amount * Screen.Height;
		if ( Modulate )
		{
			float alpha = 0;
			foreach ( var particle in particles ) alpha += particle.Alpha;
			strength *= alpha / particles.Count;
		}
		Renderer.RefractionStrength = strength;
	}
}
