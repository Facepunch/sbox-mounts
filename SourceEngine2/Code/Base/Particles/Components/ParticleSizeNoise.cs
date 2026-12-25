using Sandbox;
using System;

namespace SourceEngine2.Base;

/// <summary>Sample the starting diameter once at the particle's emission position and time.</summary>
[Hide]
sealed class ParticleSizeNoise : ParticleController
{
	[Property] public Vector2 Diameter { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float SpatialFrequency { get; set; }
	[Property] public float TemporalFrequency { get; set; }
	[Property] public float WorldFrequency { get; set; }

	protected override void OnParticleCreated( Particle p )
	{
		var point = p.Position * SpatialFrequency + Offset + Vector3.One * (p.BornTime * TemporalFrequency + Time.Now * WorldFrequency);
		var noise = Sandbox.Utility.Noise.Perlin( point.x, point.y, point.z );
		p.Size = p.StartScale = MathF.Max( 0, float.Lerp( Diameter.x, Diameter.y, noise ) );
	}
}
