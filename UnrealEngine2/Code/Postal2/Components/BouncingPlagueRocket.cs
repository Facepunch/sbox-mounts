using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class BouncingPlagueRocket : Rocket
{
	[Property] public float Damping { get; set; }
	[Property] public float Gravity { get; set; }
	[Property] public GameObject Sparks { get; set; }
	[Property] public SoundFile BounceSound { get; set; }
	Vector3 thrust;
	float extraDamping;
	TimeUntil gravityStarts;

	protected override Vector3 Accelerate( ref Vector3 velocity )
	{
		if ( thrust == Vector3.Zero )
		{
			thrust = WorldRotation.Forward * Flight.Thrust;
			gravityStarts = 1;
		}
		if ( velocity.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( velocity );
		return gravityStarts > 0 ? thrust : thrust + Vector3.Up * Gravity;
	}

	protected override bool Bounce( Collision collision )
	{
		extraDamping += Game.Random.Float( 0.05f );
		if ( extraDamping > 0.7f ) extraDamping = -0.2f + Game.Random.Float( 0.05f );
		var velocity = Vector3.Reflect( IncomingVelocity, collision.Contact.Normal ) * (Damping + extraDamping);
		Body.Velocity = velocity.ClampLength( Flight.MaxSpeed );
		WorldRotation = Rotation.LookAt( velocity );
		Transform.ClearInterpolation();
		thrust = velocity.Normal * Flight.Thrust;
		gravityStarts = 0.3f;
		PlayBounce( collision.Contact.Point, collision.Contact.Normal );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBounce( Vector3 point, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		Sparks.Clone( point, Rotation.LookAt( normal ) );
		var sound = Sound.PlayFile( BounceSound, pitch: 0.7f * Game.Random.Float( 0.96f, 1.04f ) );
		if ( !sound.IsValid() ) return;
		sound.Position = point;
		sound.Distance = 150 * Units.InchesPerUnit;
	}
}
