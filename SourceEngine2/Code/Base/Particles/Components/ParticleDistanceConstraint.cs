using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleDistanceConstraint : ParticleController
{
	[Property] public float Minimum { get; set; }
	[Property] public float Maximum { get; set; }
	[Property] public Vector3 Offset { get; set; }

	Vector3 center;
	protected override void OnBeforeStep( float delta ) => center = WorldTransform.PointToWorld( Offset );

	protected override void OnParticleStep( Particle p, float life )
	{
		var offset = p.Position - center;
		var distance = offset.Length;
		if ( distance > 0 ) p.Position = center + offset * (Math.Clamp( distance, Minimum, Math.Max( Minimum, Maximum ) ) / distance);
	}
}
