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

	int next;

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
