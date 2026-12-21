using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleVelocityNoise : ParticleController
{
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }
	[Property] public float SpatialFrequency { get; set; }
	[Property] public float TemporalFrequency { get; set; }
	[Property] public float Offset { get; set; }

	protected override void OnParticleCreated( Particle p )
	{
		var x = p.Position * SpatialFrequency + Vector3.One * (p.BornTime * TemporalFrequency + Offset);
		var noise = new Vector3( Sample( x ), Sample( x + Vector3.Left ), Sample( x + Vector3.Up ) );
		p.Velocity += Minimum + (Maximum - Minimum) * noise;
	}

	static float Sample( Vector3 v ) => Sandbox.Utility.Noise.Perlin( v.x, v.y, v.z );
}
