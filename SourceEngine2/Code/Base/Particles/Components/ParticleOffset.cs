using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleOffset : ParticleController
{
	[Property] public ParticleVector3 Offset { get; set; }
	[Property] public bool Local { get; set; }
	[Property] public bool RelativeSize { get; set; }

	protected override void OnParticleCreated( Particle p )
	{
		var offset = Offset.Evaluate( p, 1 );
		if ( RelativeSize ) offset *= p.StartScale * 0.5f;
		p.Position += Local ? WorldRotation * offset : offset;
		p.StartPosition = p.Position;
	}
}
