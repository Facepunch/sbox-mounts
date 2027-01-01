using Sandbox;
using System;

namespace SourceEngine2.Base;

/// <summary>Distribute a burst along a local segment, sizing and animating each sprite at its position.</summary>
[Hide]
sealed class ParticleBurstProfile : ParticleController
{
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public Curve Distribution { get; set; }
	[Property] public ParticleFloat LengthScale { get; set; } = 1;
	[Property] public Curve? SizeScale { get; set; }
	[Property] public Vector2? FrameRange { get; set; }

	int index;
	float length;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		index = 0;
		length = LengthScale.Evaluate( 0, Random.Shared.NextSingle() );
	}

	protected override void OnParticleCreated( Particle p )
	{
		var t = Math.Clamp( Distribution.Evaluate( index++ ) * length, 0, 1 );
		p.Position += WorldRotation * (WorldScale * Vector3.Lerp( Start, End, t ));
		p.StartPosition = p.Position;
		if ( SizeScale is { } size ) p.Size = p.StartScale *= size.Evaluate( t );
		if ( FrameRange is { } frames ) p.SequenceTime.z = float.Lerp( frames.x, frames.y, t );
	}
}
