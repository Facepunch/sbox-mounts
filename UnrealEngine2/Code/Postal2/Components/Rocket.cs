using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public class Rocket : Component, Component.ICollisionListener
{
	public record struct FlightSettings( float EjectSpeed, float TossZ, float Boost, float Thrust, float MaxSpeed,
		Vector3 FallAcceleration, float DefaultFuel, float FallTime );
	[Property] public FlightSettings Flight { get; set; }
	[Property] public GameObject ExplosionPrefab { get; set; }
	[Property] public SoundEvent ImpactSound { get; set; }
	[Property] public SoundPointComponent EjectSound { get; set; }
	[Property] public SoundPointComponent MotorSound { get; set; }
	[Property] public GameObject Smoke { get; set; }
	[Property] public GameObject Fire { get; set; }
	[Property] public GameObject EjectPuff { get; set; }
	[Property] public GameObject BurnoutPuff { get; set; }
	internal GameObject Attacker { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }
	public enum Phase : byte { Idle, Ejected, Flying, Tumbling }
	[Sync( SyncFlags.FromHost )] Phase phase { get; set; }
	Phase displayedPhase;
	TimeSince launched;
	float fuel;
	protected Vector3 IncomingVelocity { get; private set; }

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || displayedPhase == phase ) return;
		displayedPhase = phase;
		if ( EjectSound is not null ) EjectSound.Enabled = phase == Phase.Ejected;
		if ( MotorSound is not null ) MotorSound.Enabled = phase == Phase.Flying;
		if ( Smoke is not null ) Smoke.Enabled = phase is Phase.Flying or Phase.Tumbling;
		Fire.Enabled = phase == Phase.Flying;
		if ( phase == Phase.Ejected ) EjectPuff?.Clone( WorldPosition );
		if ( phase == Phase.Tumbling ) BurnoutPuff?.Clone( WorldPosition );
	}

	internal void Launch( Vector3 ownerVelocity, float charge, bool powered = false )
	{
		var forward = WorldRotation.Forward;
		Body.Velocity = forward * (Flight.EjectSpeed + (powered ? Flight.Boost : 0) + Vector3.Dot( ownerVelocity, forward )) + Vector3.Up * Flight.TossZ;
		IncomingVelocity = Body.Velocity;
		fuel = charge + Flight.DefaultFuel;
		launched = 0;
		phase = powered ? Phase.Flying : Phase.Ejected;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || phase == Phase.Idle ) return;
		if ( launched >= fuel + Flight.FallTime )
		{
			GameObject.Destroy();
			return;
		}

		var velocity = Body.Velocity;
		if ( phase == Phase.Ejected && launched >= 0.4f )
		{
			velocity += WorldRotation.Forward * Flight.Boost;
			phase = Phase.Flying;
		}
		if ( phase == Phase.Flying && launched >= fuel )
		{
			velocity = new( velocity.x * 0.5f, velocity.y * 0.5f, velocity.z > 0 ? velocity.z * 0.5f : velocity.z );
			// The spent rocket pitches nose-down at 8000 Unreal rotation units per second.
			Body.AngularVelocity = WorldRotation.Left * (8000f / 65536 * System.MathF.Tau);
			phase = Phase.Tumbling;
		}
		var acceleration = phase == Phase.Flying ? Accelerate( ref velocity ) : Flight.FallAcceleration;
		Body.Velocity = IncomingVelocity = (velocity + acceleration * Time.Delta).ClampLength( Flight.MaxSpeed );
	}

	protected virtual Vector3 Accelerate( ref Vector3 velocity ) => WorldRotation.Forward * Flight.Thrust;

	protected virtual bool Bounce( Collision collision ) => false;

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		var other = collision.Other.GameObject;
		if ( !Networking.IsHost || phase == Phase.Idle || collision.Other.IsTrigger || !other.IsValid() ) return;
		var player = other.GetComponentInParent<PlayerController>();
		var pawn = player.IsValid() ? player.GameObject : other.GetComponentInParent<BaseNpc>()?.GameObject;
		var rocket = other.GetComponentInParent<Rocket>();
		if ( rocket.IsValid() && rocket.Attacker == Attacker ) return;
		bool wall = !pawn.IsValid() && collision.Other.Body?.BodyType == PhysicsBodyType.Static;
		if ( wall && phase != Phase.Tumbling && Bounce( collision ) )
		{
			phase = Phase.Flying;
			return;
		}
		if ( phase != Phase.Tumbling && !wall
			&& !rocket.IsValid() && (!pawn.IsValid() || pawn == Attacker || !BaseNpc.IsLiveTarget( pawn )) ) return;

		phase = Phase.Idle;
		var blast = ExplosionPrefab.Clone( wall ? WorldPosition : collision.Contact.Point );
		var explosion = blast.GetComponent<Explosion>();
		explosion.ImpactSound = ImpactSound;
		explosion.Ignite( Attacker, pawn.IsValid(), false );
		blast.NetworkSpawn();
		GameObject.Destroy();
	}
}
