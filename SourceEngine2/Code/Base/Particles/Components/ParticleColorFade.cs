using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleColorFade : ParticleController
{
	[Property] public ParticleGradient Start { get; set; } = Color.White;
	[Property] public Color End { get; set; }
	[Property] public Vector2 Interval { get; set; } = new( 0, 1 );
	[Property] public bool Smooth { get; set; }

	protected override void OnParticleStep( Particle p, float life )
	{
		float t = life.Remap( Interval.x, Interval.y );
		if ( Smooth ) t = t * t * (3 - 2 * t);
		var tint = ParticleEffect.Tint * new Color( ParticleEffect.Brightness.Evaluate( p, 1 ), 1 );
		p.Color = Color.Lerp( Start.Evaluate( p, 2 ), End, t ) * tint;
	}
}
