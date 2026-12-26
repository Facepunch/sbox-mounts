using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticlePath : ParticleController
{
	[Property] public GameObject Start { get; set; }
	[Property] public GameObject End { get; set; }
	[Property] public Vector3 StartOffset { get; set; }
	[Property] public Vector3 EndOffset { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public int Steps { get; set; }
	[Property] public bool Loop { get; set; }

	[Property] public Curve? Lifetime { get; set; }
	[Property] public Curve? LifetimeScale { get; set; }
	[Property] public Curve? Count { get; set; }
	[Property] public Vector2 CountBounds { get; set; }

	int next;

	// Emitters sample their burst size when enabled, so apply the shot distance before that.
	internal void SetDistance( float distance )
	{
		if ( Lifetime is { } lifetime )
			GetComponent<ParticleEffect>( true ).Lifetime = lifetime.Evaluate( distance ) * (LifetimeScale?.Evaluate( distance ) ?? 1);

		if ( Count is { } count && GetComponent<ParticleEmitter>( true ) is { } emitter )
		{
			var value = count.Evaluate( distance );
			if ( CountBounds.y > CountBounds.x ) value = Math.Clamp( value, CountBounds.x, CountBounds.y );
			Steps = Math.Max( 0, (int)value );
			emitter.Burst = Steps;
		}
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		next = 0;
	}

	protected override void OnParticleCreated( Particle p )
	{
		if ( !Start.IsValid() || !End.IsValid() ) return;
		var a = Start.WorldTransform.PointToWorld( StartOffset );
		var b = End.WorldTransform.PointToWorld( EndOffset );
		var t = Steps <= 0 ? p.Rand( 1 ) : next / (float)Math.Max( 1, Steps - 1 );
		if ( Steps > 0 && ++next >= Steps ) next = Loop ? 0 : Steps - 1;
		var position = Vector3.Lerp( a, b, t );
		if ( Radius > 0 ) position += Vector3.Random * (Radius * p.Rand( 2 ));
		p.Position = p.StartPosition = position;
	}
}
