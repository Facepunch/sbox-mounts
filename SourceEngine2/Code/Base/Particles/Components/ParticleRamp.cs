using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleRamp : ParticleController
{
	public enum Target { Size, Pitch, Yaw, Roll }

	[Property] public Target Channel { get; set; }
	[Property] public ParticleFloat Rate { get; set; }
	[Property] public ParticleFloat Start { get; set; }
	[Property] public ParticleFloat End { get; set; } = 1;
	[Property] public bool RelativeTime { get; set; }

	float step;
	protected override void OnBeforeStep( float delta ) => step = delta;

	protected override void OnParticleStep( Particle p, float life )
	{
		var time = RelativeTime ? life : p.Age;
		if ( time < Start.Evaluate( p, 1 ) || time >= End.Evaluate( p, 2 ) ) return;
		var change = Rate.Evaluate( p, 3 ) * step;
		switch ( Channel )
		{
			case Target.Size: p.StartScale = Math.Max( 0, p.StartScale + change ); break;
			case Target.Pitch: p.StartAngles.pitch += change; break;
			case Target.Yaw: p.StartAngles.yaw += change; break;
			case Target.Roll: p.StartAngles.roll += change; break;
		}
	}
}
