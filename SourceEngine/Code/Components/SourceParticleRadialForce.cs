using System;

namespace Source1;

[Category( "Source 1" )]
public sealed class SourceParticleRadialForce : ParticleController
{
	[Property] public bool Twist { get; set; }
	[Property] public float Amount { get; set; }
	[Property] public float Falloff { get; set; }
	[Property] public Vector3 Axis { get; set; }
	[Property] public bool LocalAxis { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	Vector3 _center, _axis;
	float _age, _impulse;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta )
	{
		_center = WorldPosition;
		_axis = (LocalAxis ? WorldRotation * Axis : Axis).Normal;
		_age += delta;
		_impulse = Amount * delta * SourceParticleMath.Strength( _age, FadeIn, FadeOut, Period );
	}

	protected override void OnParticleStep( Particle particle, float life )
	{
		var offset = particle.Position - _center;
		var distance = offset.Length;
		if ( distance <= 0.0001f || _impulse == 0 ) return;
		var direction = offset / distance;
		var force = Twist ? direction.Cross( _axis ) : -direction * (Falloff == 0 ? 1 : MathF.Pow( distance, -Falloff ));
		particle.Velocity += force * (_impulse * particle.TimeScale);
	}
}
