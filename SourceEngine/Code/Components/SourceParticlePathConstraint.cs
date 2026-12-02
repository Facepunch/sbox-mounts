using System;

namespace Source1;

/// <summary>Keeps particles near the authored quadratic path as they travel between two control points.</summary>
[Category( "Source 1" )]
public sealed class SourceParticlePathConstraint : ParticleController
{
	[Property] public float TravelTime { get; set; }
	[Property] public float Midpoint { get; set; }
	[Property] public float Bulge { get; set; }
	[Property] public int BulgeControl { get; set; }
	[Property] public float Minimum { get; set; }
	[Property] public Vector3 Radii { get; set; }
	internal GameObject Start { get; set; }
	internal GameObject End { get; set; }

	protected override void OnAfterStep( float delta )
	{
		if ( delta <= 0 || !Start.IsValid() || !End.IsValid() ) return;
		var a = Start.WorldPosition;
		var b = End.WorldPosition;
		var span = b - a;
		var mid = a + span * Midpoint;
		var direction = BulgeControl == 2 ? End.WorldRotation.Forward : Start.WorldRotation.Forward;
		mid += BulgeControl == 0 ? Vector3.Random * Bulge
			: direction * (Bulge * span.Length * (1 - MathF.Abs( span.Normal.Dot( direction ) )));
		foreach ( var particle in ParticleEffect.Particles )
		{
			var t = Math.Clamp( particle.Age / Math.Max( TravelTime, 0.001f ), 0, 1 );
			var u = 1 - t;
			var center = a * (u * u) + mid * (2 * u * t) + b * (t * t);
			var radius = Radii.x * (u * u) + Radii.y * (2 * u * t) + Radii.z * (t * t);
			var offset = particle.Position - center;
			var correction = offset.Normal * Math.Clamp( offset.Length, Minimum, Math.Max( Minimum, radius ) ) - offset;
			particle.Position += correction;
			particle.Velocity += correction / delta;
		}
	}
}
