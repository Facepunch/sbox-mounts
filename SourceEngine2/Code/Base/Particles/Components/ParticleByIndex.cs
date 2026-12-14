using Sandbox;
using System;

namespace SourceEngine2.Base;

/// <summary>Vary the initial properties of successive particles in a burst or stream.</summary>
[Hide]
sealed class ParticleByIndex : ParticleController
{
	public enum Target { Size, Lifetime, Sequence, Opacity }

	[Property] public Target Channel { get; set; }
	[Property] public Vector2 Input { get; set; }
	[Property] public Curve Output { get; set; }
	[Property] public bool Multiply { get; set; }
	[Property] public bool Wrap { get; set; }
	[Property] public bool OnlyInRange { get; set; }
	[Property] public ParticleFade Fade { get; set; }

	int next;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		next = 0;
	}

	protected override void OnParticleCreated( Particle p )
	{
		var index = next++;
		var t = Input.x == Input.y ? (index >= Input.x ? 1f : 0f) : (index - Input.x) / (Input.y - Input.x);
		if ( Channel == Target.Opacity && Fade is null ) p.Alpha = ParticleEffect.Alpha.Evaluate( p, 3 );
		if ( OnlyInRange && (t < 0 || t > 1) ) return;
		var value = Output.Evaluate( Wrap ? t - MathF.Floor( t ) : Math.Clamp( t, 0, 1 ) );
		switch ( Channel )
		{
			case Target.Size:
				p.Size = p.StartScale = Multiply ? p.StartScale * value : value;
				break;
			case Target.Lifetime:
				p.DeathTime = p.BornTime + (Multiply ? p.LifeTimeRemaining * value : value);
				break;
			case Target.Sequence:
				p.Sequence = (int)(Multiply ? p.Sequence * value : value);
				break;
			case Target.Opacity:
				if ( Fade is null ) p.Alpha = Multiply ? p.Alpha * value : value;
				else Fade.SetOpacity( p, value, Multiply );
				break;
		}
	}
}
