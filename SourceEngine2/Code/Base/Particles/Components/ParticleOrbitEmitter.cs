using Sandbox;
using System;

namespace SourceEngine2.Base;

// The standard ring emitter chooses an independent random angle for each particle.
[Hide]
sealed class ParticleOrbitEmitter : ParticleEmitter
{
	[Property] public Rotation Orientation { get; set; } = Rotation.Identity;
	[Property] public ParticleFloat ParticlesPerOrbit { get; set; }
	[Property] public ParticleFloat Radius { get; set; }
	[Property] public ParticleFloat Thickness { get; set; }
	[Property] public ParticleFloat Speed { get; set; }
	[Property] public bool HorizontalVelocity { get; set; }

	int index;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		index = 0;
	}

	public override bool Emit( ParticleEffect target )
	{
		float count = Math.Max( 1, ParticlesPerOrbit.Evaluate( Delta, EmitRandom ) );
		float angle = MathF.Tau * index++ / count;
		var dir = WorldRotation * Orientation * new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0 );
		float radius = Radius.Evaluate( Delta, EmitRandom ) + Thickness.Evaluate( Delta, EmitRandom ) * Random.Shared.NextSingle();
		var p = target.Emit( WorldPosition + dir * WorldScale * radius, Delta );
		if ( p is not null )
			p.Velocity += (HorizontalVelocity ? dir.WithZ( 0 ) : dir) * Speed.Evaluate( Delta, Random.Shared.NextSingle() );
		return true;
	}
}
