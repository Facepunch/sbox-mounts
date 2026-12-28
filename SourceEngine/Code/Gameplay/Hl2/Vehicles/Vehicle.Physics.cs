using System;

namespace Source1.Hl2;

public abstract partial class Vehicle : Component.ICollisionListener
{
	protected const float Mph = 17.6f;
	protected const float Travel = 12;

	TimeUntil _nextImpact;
	float _speedBeforeStep;

	// The rigidbody already damages what we hit. Only pass the driver's share of a crash to the seat.
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _nextImpact > 0 ) return;
		var speed = MathF.Abs( collision.Contact.NormalSpeed );
		if ( speed < 120 ) return;
		_nextImpact = 0.2f;
		var jolt = MathF.Abs( _speedBeforeStep - Body.Velocity.Length );
		Impact( _speedBeforeStep, jolt );

		if ( GetOccupant<IDamageable>() is not { } driver ) return;
		var other = collision.Other;
		if ( other.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not null ) return;

		// Source's playerVehicleLinearTable uses the change in chassis speed across the step.
		// An impact can be split across several hull contacts, each with only part of the impulse.
		var damage = jolt switch
		{
			< 450 => 0, < 600 => 5, < 700 => 10, < 1000 => 25, < 1500 => 50, < 2000 => 100, _ => 500
		};
		if ( damage == 0 ) return;
		if ( other.Body is { MotionEnabled: true } body )
		{
			if ( body.Mass < 80 ) return;
			if ( body.Mass < 150 ) damage = 5;
		}

		var hit = new DamageInfo( damage, GameObject, GameObject ) { Position = collision.Contact.Point };
		hit.Tags.Add( DamageTags.Crush );
		hit.Tags.Add( "vehicle" );
		driver.OnDamage( hit );
	}

	// Bullets can hit the exposed driver directly. Hull hits and rigidbody self-damage mustn't count twice.
	public override void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || damage.Tags.Has( "impact" ) || damage.Tags.Has( DamageTags.Crush ) || damage.Tags.Has( DamageTags.Bullet ) ) return;
		GetOccupant<IDamageable>()?.OnDamage( damage );
	}

	protected SceneTraceResult TraceGround( Vector3 start, Vector3 end ) =>
		Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "water" ).Run();

	protected Vector3 ContactVelocity( PhysicsBody other, Vector3 point ) =>
		Body.GetVelocityAtPoint( point ) - (other.IsValid() ? other.GetVelocityAtPoint( point ) : Vector3.Zero);

	// Each contact supports one quarter of the chassis. Transfer the reaction to movable ground.
	protected void ApplyContact( PhysicsBody other, Vector3 point, Vector3 acceleration )
	{
		var force = acceleration * (Body.Mass * 0.25f);
		Body.ApplyForceAt( point, force );
		if ( other.IsValid() && other.MotionEnabled )
			other.ApplyForceAt( point, -force );
	}
}
