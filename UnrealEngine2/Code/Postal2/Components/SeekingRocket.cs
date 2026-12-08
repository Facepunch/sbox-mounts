using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SeekingRocket : Rocket
{
	public record struct Guidance( float Radius, float Interval, float Turn, float Thrust, float Gravity );
	public record struct ReboundSettings( int Limit, float Damping, float MinSpeed, float Delay, float RecoveryDamping, float JumpSpeed );
	[Property] public ReboundSettings Rebound { get; set; }
	[Property] public GameObject BounceSmoke { get; set; }
	[Property] public GameObject BounceSparks { get; set; }
	[Property] public SoundEvent BounceSound { get; set; }
	[Property] public Guidance Settings { get; set; }
	GameObject target;
	TimeUntil nextTurn;
	Vector3 acceleration;
	int bounces, floorHits;
	TimeUntil? recover, hold;
	float turn, thrust, alignment;

	internal static GameObject TargetFor( GameObject hit, GameObject attacker )
	{
		if ( !hit.IsValid() ) return null;
		var npc = hit.GetComponentInParent<BaseNpc>();
		if ( npc.IsValid() && (npc.Health <= 0 || npc.GetDisposition( attacker ) == Disposition.Friendly) ) return null;
		var pawn = npc?.GameObject ?? hit.GetComponentInParent<PlayerController>()?.GameObject;
		return pawn.IsValid() && pawn != attacker && BaseNpc.IsLiveTarget( pawn ) ? pawn : null;
	}

	internal void Acquire( GameObject locked, Vector3 point )
	{
		turn = Settings.Turn;
		thrust = Settings.Thrust;
		target = FindTarget( GameObject, Attacker, locked, point, Settings.Radius );
	}

	internal static GameObject FindTarget( GameObject projectile, GameObject attacker, GameObject locked, Vector3 point, float radius )
	{
		var target = TargetFor( locked, attacker );
		if ( target.IsValid() ) return target;
		float nearest = radius * radius;
		foreach ( var candidate in projectile.Scene.FindInPhysics( new Sphere( point, radius ) ) )
		{
			var pawn = TargetFor( candidate, attacker );
			if ( !pawn.IsValid() ) continue;
			var center = Center( pawn );
			float distance = center.DistanceSquared( point );
			if ( distance >= nearest ) continue;
			var hit = projectile.Scene.Trace.Ray( point, center ).IgnoreGameObjectHierarchy( projectile ).WithoutTags( "trigger" ).Run();
			if ( hit.Hit && TargetFor( hit.GameObject, attacker ) != pawn ) continue;
			nearest = distance;
			target = pawn;
		}
		return target;
	}

	static Vector3 Center( GameObject pawn ) => pawn.GetComponent<Collider>()?.GetWorldBounds().Center ?? pawn.WorldPosition;

	protected override bool Bounce( Collision collision )
	{
		if ( ++bounces >= Rebound.Limit ) return false;
		var normal = collision.Contact.Normal;
		if ( Vector3.Dot( normal, IncomingVelocity ) > 0 ) normal = -normal;
		bool modern = Rebound.JumpSpeed > 0;
		var velocity = Vector3.Reflect( IncomingVelocity, normal );
		if ( !modern || target.IsValid() ) velocity *= Rebound.Damping;
		target = TargetFor( target, Attacker );
		if ( modern ) velocity = Scatter( velocity, normal );
		Body.Velocity = velocity;
		acceleration = Vector3.Up * Settings.Gravity;
		nextTurn = Rebound.Delay;
		if ( modern ) recover ??= 0.6f;
		PresentBounce( collision.Contact.Point, normal );
		return true;
	}

	Vector3 Scatter( Vector3 velocity, Vector3 normal )
	{
		if ( normal.z < -0.7f && ++floorHits >= 4 )
		{
			floorHits = 0;
			velocity.z += Game.Random.Float( Rebound.JumpSpeed );
		}
		velocity += Vector3.Random.Normal * (0.5f * Rebound.MinSpeed);
		if ( velocity.Length < Rebound.MinSpeed ) velocity = (velocity.Normal + normal * Game.Random.Float()) * Rebound.MinSpeed;
		return velocity;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentBounce( Vector3 point, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		BounceSmoke.Clone( WorldPosition );
		BounceSparks.Clone( point, Rotation.LookAt( normal ) );
		Sound.Play( BounceSound, point );
	}

	protected override Vector3 Accelerate( ref Vector3 velocity )
	{
		if ( acceleration == Vector3.Zero )
		{
			acceleration = WorldRotation.Forward * Flight.Thrust;
			nextTurn = Settings.Interval;
		}
		if ( nextTurn <= 0 && recover is { } delay && delay <= 0 )
		{
			recover = null;
			if ( !target.IsValid() ) Acquire( null, WorldPosition );
			else
			{
				velocity = velocity.Normal * System.MathF.Max( Rebound.MinSpeed, velocity.Length * Rebound.RecoveryDamping );
				thrust = Game.Random.Float( Settings.Thrust * 0.3f );
				turn = 2.3f * Settings.Turn;
				alignment = Game.Random.Float( 0.05f ) - 0.99f;
			}
		}
		if ( nextTurn <= 0 && target.IsValid() )
		{
			nextTurn = Settings.Interval;
			var to = (Center( target ) - WorldPosition).Normal;
			float speed = velocity.Length;
			if ( hold is { } pause && pause <= 0 )
			{
				hold = null;
				turn = Settings.Turn;
				thrust = Settings.Thrust;
				speed += Rebound.JumpSpeed;
			}
			if ( Vector3.Dot( to, velocity ) != 0 )
			{
				var heading = (to * (turn * speed) + velocity).Normal;
				velocity = heading * speed;
				if ( thrust < Settings.Thrust && !hold.HasValue )
				{
					if ( Vector3.Dot( heading, -to ) < alignment ) hold = 1f;
					else thrust += 10 * Units.InchesPerUnit;
				}
				acceleration = Vector3.Up * Settings.Gravity;
				if ( thrust >= Settings.Thrust ) acceleration += heading * thrust;
			}
		}
		if ( velocity.LengthSquared > 0 ) WorldRotation = Rotation.LookAt( velocity );
		return acceleration;
	}
}
