using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleInheritance : ParticleController
{
	[Property] public ParticleEffect Source { get; set; }
	[Property] public bool Randomize { get; set; }
	[Property] public int Stride { get; set; } = 1;
	[Property] public bool Position { get; set; }
	[Property] public float VelocityScale { get; set; }
	[Property] public bool Orientation { get; set; }
	[Property] public float Size { get; set; }
	[Property] public float Tint { get; set; }

	int next;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		next = 0;
	}

	protected override void OnParticleCreated( Particle p )
	{
		if ( !Source.IsValid() || Source.Particles.Count == 0 ) return;
		var particles = Source.Particles;
		var index = Randomize ? Random.Shared.Next( particles.Count ) : next % particles.Count;
		next = (index + Math.Max( 0, Stride )) % particles.Count;
		var from = particles[index];
		if ( Position ) p.StartPosition = p.Position = from.Position;
		if ( VelocityScale != 0 ) p.Velocity = from.Velocity * VelocityScale;
		if ( Orientation ) p.StartAngles = p.Angles = from.Angles;
		if ( Size != 0 ) p.Size = p.StartScale = from.Size.x * Size;
		if ( Tint != 0 ) p.Color = from.Color * new Color( Tint, 1 );
	}
}
