using System;

namespace Source1;

/// <summary>Constrain particles to a spherical shell around a control point.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleDistanceConstraint : ParticleController
{
	[Property] public Vector3 Offset { get; set; }
	[Property] public bool GlobalCenter { get; set; }
	[Property] public Vector2 Distance { get; set; } = new( 0, 100 );

	protected override void OnAfterStep( float delta )
	{
		if ( delta <= 0 ) return;
		var center = GlobalCenter ? Offset : WorldPosition + WorldRotation * Offset;
		foreach ( var particle in ParticleEffect.Particles )
		{
			var radial = particle.Position - center;
			var length = radial.Length;
			if ( length == 0 || (length >= Distance.x && length <= Distance.y) ) continue;
			var correction = radial * (Math.Clamp( length, Distance.x, Distance.y ) / length - 1);
			particle.Position += correction;
			particle.Velocity += correction / delta;
		}
	}
}
