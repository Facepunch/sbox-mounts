using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleVelocityNoise : ParticleController
{
	[Property] public GameObject VelocitySpace { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }
	[Property] public float SpatialFrequency { get; set; }
	[Property] public float TemporalFrequency { get; set; }
	[Property] public float Offset { get; set; }
	[Property] public Curve? Strength { get; set; }

	TimeSince started;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		started = 0;
	}

	protected override void OnParticleCreated( Particle p )
	{
		var x = p.Position * SpatialFrequency + Vector3.One * (p.BornTime * TemporalFrequency + Offset);
		var noise = new Vector3( Sample( x ), Sample( x + Vector3.Left ), Sample( x + Vector3.Up ) );
		var velocity = (Minimum + (Maximum - Minimum) * noise) * (Strength?.Evaluate( started ) ?? 1);
		p.Velocity += VelocitySpace.IsValid() ? VelocitySpace.WorldRotation * velocity : velocity;
	}

	static float Sample( Vector3 v ) => Sandbox.Utility.Noise.Perlin( v.x, v.y, v.z );
}
