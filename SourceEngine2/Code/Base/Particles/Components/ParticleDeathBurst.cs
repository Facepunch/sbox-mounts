using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleDeathBurst : ParticleController
{
	[Property] public ParticleEffect Target { get; set; }
	[Property] public ParticleFloat Count { get; set; } = 1;
	[Property] public bool Velocity { get; set; }
	[Property] public bool Roll { get; set; }
	[Property] public bool Orientation { get; set; }

	protected override void OnParticleDestroyed( Particle p )
	{
		if ( !Target.IsValid() || !Target.Active || !ParticleEffect.Active ) return;
		var count = (int)Count.Evaluate( p, 1 );
		for ( int i = 0; i < count && !Target.IsFull; i++ )
		{
			var child = Target.Emit( p.Position, 0 );
			if ( Velocity ) child.Velocity = p.Velocity;
			if ( Orientation ) child.StartAngles = p.Angles;
			if ( Roll ) child.StartAngles.roll = p.Angles.roll;
		}
	}
}
