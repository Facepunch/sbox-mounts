using Source1.Portals;

namespace Source1.Portal;

/// <summary>Rocket turret ordnance. A physical collider lets Hammer missile filters
/// see the rocket and lets it use the same portal crossing as any other body.</summary>
[Hide]
public sealed class SentryMissile : Projectile, Component.ICollisionListener
{
	internal const string ClassTag = ActivatorFilter.ClassTag + "rocket_turret_projectile";
	protected override float? Physical => 1;
	protected override float Lifetime => 20;
	protected internal override BlastMode Blast => BlastMode.Traced;
	SoundHandle _flight;
	bool _spent;
	Rigidbody _body;
	GameObject _impactTarget;
	Vector3 _impactPoint;

	protected override Collider CreateCollider( float halfSize )
	{
		GameObject.Tags.Add( ClassTag );
		var sphere = GameObject.AddComponent<SphereCollider>();
		sphere.Radius = halfSize;
		return sphere;
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Application.IsDedicatedServer && Sounds.Sound( "NPC_FloorTurret.RocketFlyLoop", MountName ) is { } loop )
			_flight = GameObject.PlaySound( loop );
		if ( !Networking.IsHost ) return;

		PortalSurface.InstallCollisionRules( Scene );
		_body = GetComponent<Rigidbody>();
		_body.Gravity = false;
		_body.LinearDamping = 0;
		_body.AngularVelocity = Vector3.Zero;
		_body.CollisionEventsEnabled = true;
		_body.EnableImpactDamage = false;
	}

	protected override bool Simulate()
	{
		if ( _spent ) return false;

		// Sweep up to the next physics step. Detonate on a direct player hit
		// before the player's rigidbody applies its own impact damage.
		var hit = Scene.Trace.Sphere( Physical.Value, WorldPosition, WorldPosition + _body.Velocity * Time.Delta )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Run();
		if ( !hit.Hit || !hit.GameObject.IsValid() || !hit.GameObject.GetComponentInParent<PlayerController>().IsValid() )
			return true;

		_spent = true;
		WorldPosition = hit.EndPosition;
		Explode();
		return false;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || _spent ) return;
		_spent = true;
		if ( collision.Other.GameObject.GetComponentInParent<RocketSentry>().IsValid() )
		{
			GameObject.Destroy();
			return;
		}

		_impactTarget = collision.Other.GameObject;
		_impactPoint = collision.Contact.Point;
		Explode();
	}

	protected override float BlastDamageAt( GameObject target, Vector3 origin, Vector3 center, out Vector3 position )
	{
		// A ray toward the center of a wide surface can travel beyond the blast
		// radius before it reaches the pane the missile actually struck.
		if ( !_impactTarget.IsValid() || !target.IsDescendant( _impactTarget ) )
			return base.BlastDamageAt( target, origin, center, out position );

		position = _impactPoint;
		return Damage;
	}

	protected override void OnDestroy()
	{
		_flight?.Stop();
		base.OnDestroy();
	}
}
