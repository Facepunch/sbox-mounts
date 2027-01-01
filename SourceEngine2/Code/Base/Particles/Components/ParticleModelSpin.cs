using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleModelSpin : ParticleController
{
	[Property] public ParticleVector3 Axis { get; set; }
	[Property] public ParticleFloat Rate { get; set; }
	[Property] public ParticleFloat StopSpeed { get; set; }

	protected override void OnParticleCreated( Particle p )
	{
		p.AddListener( new Spin( Axis.Evaluate( p, 1 ).Normal, Rate.Evaluate( p, 2 ), StopSpeed.Evaluate( p, 3 ) ), this );
	}

	// Evaluate after collision, before the model renderer reads the final pose.
	sealed class Spin( Vector3 axis, float rate, float stopSpeed ) : Particle.BaseListener
	{
		Vector3 previous;
		float age;
		float angle;

		public override void OnEnabled( Particle p ) => previous = p.Position;
		public override void OnDisabled( Particle p ) { }

		public override void OnUpdate( Particle p, float dt )
		{
			// Repeated bounces can leave a nonzero velocity with no actual travel.
			var elapsed = p.Age - age;
			var resting = p.HitTime > 0 && p.Velocity.Length <= stopSpeed;
			if ( stopSpeed > 0 && elapsed > 0 && (resting || (p.HitTime == 0 && p.Position == previous)) )
				p.Velocity = Vector3.Zero;
			else
				angle += rate * elapsed;

			age = p.Age;
			previous = p.Position;
			if ( axis.x == 0 && axis.y == 0 )
				p.Angles.yaw += angle * axis.z;
			else
				p.Angles = (Rotation.FromAxis( axis, angle ) * p.Angles.ToRotation()).Angles();
		}
	}
}
