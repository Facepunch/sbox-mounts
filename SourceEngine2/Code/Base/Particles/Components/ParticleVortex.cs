using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleVortex : ParticleController
{
	[Property] public Vector3 Axis { get; set; } = Vector3.Up;
	[Property] public bool Local { get; set; }
	[Property] public ParticleFloat Strength { get; set; }

	Vector3 center, axis;
	float step;

	protected override void OnBeforeStep( float delta )
	{
		center = WorldPosition;
		axis = Local ? WorldRotation * Axis : Axis;
		step = delta;
	}

	protected override void OnParticleStep( Particle p, float life )
	{
		var direction = Vector3.Cross( axis, p.Position - center ).Normal;
		p.Velocity += direction * (Strength.Evaluate( p, 1 ) * step);
	}
}
