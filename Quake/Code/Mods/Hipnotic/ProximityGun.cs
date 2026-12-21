namespace Quake.Mods.Hipnotic;

public sealed class ProximityGun : Launcher
{
	[Property] public string Warning { get; set; }

	protected override LauncherProjectile CreateProjectile( GameObject go )
	{
		var mine = go.AddComponent<ProximityMine>();
		mine.Warning = Warning;
		return mine;
	}
}

[Hide]
public sealed class ProximityMine : LauncherProjectile, Component.IDamageable
{
	internal string Warning;
	public float Health { get; set; } = 5;
	private TimeUntil check, expires;
	private GameObject support;
	private Transform supportPose;
	private bool armed, triggered;

	protected override void OnStart()
	{
		check = 2;
		expires = Game.Random.Float( 15, 25 );
		BlastDamage = 95;
	}

	protected override void OnGrenadeContact( Collision hit )
	{
		var other = hit.Other.GameObject;
		if ( support.IsValid() || triggered || other.GetComponentInParent<ProximityMine>().IsValid() ) return;
		if ( other.GetComponentInParent<IDamageable>() is { Health: > 0 } || other.GetComponentInParent<Rigidbody>() is { Velocity.LengthSquared: > 0.01f } )
		{
			Explode( WorldPosition );
			return;
		}
		support = other;
		supportPose = other.WorldTransform;
		var body = GetComponent<Rigidbody>();
		body.MotionEnabled = false;
		GetComponent<SphereCollider>().Radius = 8;
		if ( BounceSound is not null ) MapAudio.Play( BounceSound, WorldPosition );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || check > 0 ) return;
		if ( triggered || expires <= 0 || (support is not null && (!support.IsValid() || support.WorldTransform != supportPose))
			|| Scene.GetAllComponents<ProximityMine>().Count( m => !m.triggered ) > 15 )
		{
			Explode( WorldPosition );
			return;
		}
		armed = true;
		check = 0.25f;
		foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 140 ) ) )
		{
			var actor = go.GetComponentInParent<IDamageable>() as Component;
			if ( !actor.IsValid() || actor == this || ((IDamageable)actor).Health <= 0 ) continue;
			if ( actor is not ProximityMine { support: null } && !actor.GameObject.Tags.Has( "npc" ) && !actor.GetComponent<PlayerController>().IsValid() ) continue;
			var end = actor.GetComponent<Collider>()?.GetWorldBounds().Center ?? actor.WorldPosition;
			if ( WorldPosition.DistanceSquared( end ) > 140 * 140 || Scene.Trace.Ray( WorldPosition, end )
				.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "projectile", "trigger", "npc", "player" ).Run().Hit ) continue;
			if ( Warning is not null ) MapAudio.Play( Warning, WorldPosition );
			triggered = true;
			check = 0.5f;
			break;
		}
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || !armed || triggered ) return;
		Health -= damage.Damage;
		if ( Health > 0 ) return;
		triggered = true;
		check = 0.1f;
	}
}
