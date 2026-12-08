using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public class VomitProjectile : Component, Component.IDamageable
{
	[Property] public GameObject Blast { get; set; }
	[Property] public float MaximumSpeed { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Spin { get; set; }
	[Property] public Vector3 Gravity { get; set; }

	[Property] public ProjectileSplat Splat { get; set; }

	protected GameObject attacker;
	protected Vector3 velocity, acceleration;
	protected float spinRate;
	Angles spin;
	float? damageOverride;

	internal void Launch( GameObject owner, Vector3 initialVelocity, float? damage = null )
	{
		attacker = owner;
		velocity = initialVelocity.ClampLength( MaximumSpeed );
		acceleration = Gravity;
		damageOverride = damage;
		SetSpin( Spin );
	}

	protected virtual void UpdateFlight() { }
	protected virtual bool Deflects( in DamageInfo damage ) => false;
	protected virtual bool Bounces( Vector3 normal ) => normal.z < -0.5f && System.MathF.Abs( velocity.Normal.Dot( normal ) ) < 0.4f;
	protected virtual void Bounce( Vector3 normal ) => velocity = Vector3.Reflect( velocity, normal );

	protected void SetSpin( float rate )
	{
		spinRate = rate;
		float Roll() => Game.Random.Float( -rate, rate );
		spin = new( Roll(), Roll(), Roll() );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		UpdateFlight();
		velocity = (velocity + acceleration * Time.Delta).ClampLength( MaximumSpeed );
		var end = WorldPosition + velocity * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, end ).Radius( Radius ).WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( GameObject );
		if ( attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( attacker );
		var hit = trace.Run();
		WorldRotation *= Rotation.From( spin * Time.Delta );
		if ( hit.Hit )
		{
			var pawn = SeekingRocket.TargetFor( hit.GameObject, attacker );
			bool wall = hit.Body?.BodyType == PhysicsBodyType.Static || (hit.Body?.BodyType == PhysicsBodyType.Keyframed
				&& hit.GameObject.GetComponentInParent<BaseNpc>() is null && hit.GameObject.GetComponentInParent<PlayerController>() is null);
			if ( pawn.IsValid() || wall )
			{
				WorldPosition = hit.EndPosition;
				TryPlaceSplat( hit, pawn );
				if ( !pawn.IsValid() && wall && Bounces( hit.Normal ) )
				{
					Bounce( hit.Normal );
					WorldPosition += hit.Normal * 0.1f;
				}
				else Explode( hit.HitPosition, hit.Normal, pawn.IsValid() );
				return;
			}
		}
		WorldPosition = end;
	}

	void TryPlaceSplat( SceneTraceResult hit, GameObject pawn )
	{
		if ( Splat.Marks is not { Length: > 0 } ) return;
		if ( pawn.IsValid() )
		{
			// On body impact, retail looks a short distance along the flight path for a wall to mark.
			hit = Scene.Trace.Ray( hit.HitPosition, hit.HitPosition + velocity.Normal * (100 * Units.InchesPerUnit) )
				.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( pawn ).WithoutTags( "trigger" ).Run();
		}
		if ( hit.Hit && IsSplatSurface( hit ) ) PlaceSplat( hit.HitPosition, hit.Normal );
	}

	static bool IsSplatSurface( SceneTraceResult hit ) => hit.Body?.BodyType == PhysicsBodyType.Static ||
		(hit.Body?.BodyType == PhysicsBodyType.Keyframed && !hit.GameObject.GetComponentInParent<Rigidbody>().IsValid()
			&& hit.GameObject.GetComponentInParent<IDamageable>() is null);

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaceSplat( Vector3 position, Vector3 normal )
	{
		if ( !Application.IsDedicatedServer ) Splat.Place( position, normal );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || damage.Damage <= 0 ) return;
		if ( damage.Tags.Has( "burn" ) || damage.Tags.Has( "shock" ) || damage.Tags.Has( "vomit" ) || damage.Tags.Has( "anthrax" ) ) return;
		if ( Deflects( damage ) ) return;
		Explode( damage.Position, Vector3.Up, false );
	}

	void Explode( Vector3 position, Vector3 normal, bool pawn )
	{
		var blast = Blast.Clone( position, Rotation.FromToRotation( Vector3.Up, normal ) );
		if ( damageOverride is { } amount ) blast.GetComponent<RadiusDamage>().DamageAmount = amount;
		blast.GetComponent<Explosion>().Ignite( attacker, pawn, !pawn && normal.z > 0.8f && Scene.Trace.Ray( position + Vector3.Up, position + Vector3.Down * (22 * Units.InchesPerUnit) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit );
		blast.NetworkSpawn();
		GameObject.Destroy();
	}
}
