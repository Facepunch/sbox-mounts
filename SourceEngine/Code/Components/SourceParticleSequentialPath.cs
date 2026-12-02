namespace Source1;

/// <summary>Places successive particles along a path between two effect-local control points.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleSequentialPath : SourceParticleInitializer
{
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public float Midpoint { get; set; } = 0.5f;
	[Property] public float Count { get; set; } = 100;
	[Property] public float Spread { get; set; }
	[Property] public bool Loop { get; set; } = true;

	float _fraction;
	float _step;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_fraction = 0;
		_step = Count > 1 ? 1 / (Count - 1) : 0;
	}

	internal override void Initialize( Particle particle )
	{
		if ( _fraction > 1.00000012f || _fraction < 0 )
		{
			if ( Loop ) _fraction -= 1;
			else
			{
				_step = -_step;
				_fraction += 2 * _step;
			}
		}

		var t = _fraction;
		var position = WorldPosition + WorldRotation * (Start + (End - Start) * (2 * (1 - t) * t * Midpoint + t * t));
		if ( Spread != 0 ) position += Particles.InCube( Spread );
		particle.StartPosition = particle.Position = position;
		_fraction += _step;
	}
}
