using Sandbox;
using System;

namespace SourceEngine2.Base;

/// <summary>Grow velocity trails in seconds of travel while preserving the burst's random length distribution.</summary>
[Hide]
sealed class ParticleBurstTrail : ParticleController
{
	[Property] public ParticleSpriteRenderer Renderer { get; set; }
	[Property] public ParticleFloat Initial { get; set; }
	[Property] public ParticleFloat LengthScale { get; set; } = 1;
	[Property] public ParticleFloat RadiusScale { get; set; } = 1;
	[Property] public float Rate { get; set; }
	[Property] public Vector2 Interval { get; set; }

	float lengthScale, radiusScale;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		lengthScale = LengthScale.Evaluate( 0, Random.Shared.NextSingle() );
		radiusScale = RadiusScale.Evaluate( 0, Random.Shared.NextSingle() );
	}

	protected override void OnParticleCreated( Particle p )
	{
		p.StartScale *= radiusScale;
		p.Size *= radiusScale;
	}

	protected override void OnAfterStep( float delta )
	{
		if ( !Renderer.IsValid() || ParticleEffect.Particles.Count == 0 ) return;
		var age = ParticleEffect.Particles[0].Age;
		var offset = MathF.Max( 0, MathF.Min( age, Interval.y ) - Interval.x ) * Rate;
		var length = Initial;
		if ( length.Type == ParticleFloat.ValueType.Curve )
		{
			var curve = length.CurveA;
			curve.ValueRange = curve.ValueRange * lengthScale + new Vector2( offset, offset );
			length.CurveA = curve;
		}
		else
		{
			length.Constants *= lengthScale;
			length.ConstantA += offset;
			length.ConstantB += offset;
		}
		Renderer.StretchTime = length;
	}
}
