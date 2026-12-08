using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class CatProjectile : Component, Component.ICollisionListener
{
	[Property] public int MaxBounces { get; set; }
	[Property] public float MaxSpeed { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public Material[] Skins { get; set; }
	[Property] public ProjectileSplat Splat { get; set; }
	[Property] public GameObject ImpactEffect { get; set; }
	[Property] public GameObject GrenadeExplosion { get; set; }
	[RequireComponent] public Rigidbody Body { get; set; }
	[Sync( SyncFlags.FromHost )] int Skin { get; set; }
	[Property] public float Fuse { get; set; }
	[Property] public float NoticeRange { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public SoundPointComponent Voice { get; set; }
	[Property] public float IntroDuration { get; set; }
	[Property] public SoundEvent FlightSound { get; set; }
	[Property] public SoundEvent BounceSound { get; set; }
	TimeUntil? expiry;
	GameObject owner;
	int bounces;
	bool explosive, finished;
	Vector3 velocity;

	internal void Launch( GameObject attacker, Vector3 ownerVelocity, CatLauncher.FireMode mode )
	{
		owner = attacker;
		if ( attacker.IsValid() && attacker.GetComponent<Rigidbody>().IsValid() )
			GameObject.AddComponent<PhysicsFilter>().Body = attacker;
		if ( Skins is { Length: > 0 } ) Skin = Game.Random.Int( 0, Skins.Length - 1 );
		explosive = mode is CatLauncher.FireMode.Grenade or CatLauncher.FireMode.BouncyGrenade;
		float duration = explosive ? Fuse : Lifetime;
		expiry = duration > 0 ? (TimeUntil)duration : null;
		bounces = mode is CatLauncher.FireMode.BouncyCat or CatLauncher.FireMode.BouncyGrenade ? MaxBounces : 0;
		var forward = WorldRotation.Forward;
		Body.Velocity = velocity = forward * (Speed + Vector3.Dot( forward, ownerVelocity ));
	}

	protected override void OnStart()
	{
		if ( Skins is { Length: > 0 } ) GetComponent<SkinnedModelRenderer>().Materials.SetOverride( 0, Skins[Skin] );
		if ( !Application.IsDedicatedServer )
			Invoke( IntroDuration, () =>
			{
				Voice.StopSound();
				Voice.SoundEvent = FlightSound;
				Voice.StartSound();
			} );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || finished ) return;
		if ( expiry is { } remaining && remaining <= 0 )
		{
			finished = true;
			if ( explosive ) Explode( false, false );
			GameObject.Destroy();
			return;
		}
		Body.Velocity = velocity = (Body.Velocity + Acceleration * Time.Delta).ClampLength( MaxSpeed );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		var other = collision.Other.GameObject;
		if ( finished || !Networking.IsHost || collision.Other.IsTrigger || !other.IsValid() || other == owner || other.IsAncestor( owner ) ) return;
		var target = other.GetComponentInParent<IDamageable>();
		bool wall = target is null && collision.Other.Body?.BodyType == PhysicsBodyType.Static;
		if ( wall && bounces > 0 )
		{
			bounces--;
			var normal = collision.Contact.Normal;
			Body.Velocity = velocity -= 2 * Vector3.Dot( velocity, normal ) * normal;
			WorldRotation = Rotation.LookAt( velocity );
			PlayWallHit( collision.Contact.Point, normal );
			return;
		}
		finished = true;
		if ( explosive )
		{
			if ( wall ) PlayWallHit( collision.Contact.Point, collision.Contact.Normal );
			Explode( other.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not null || other.GetComponentInParent<PlayerController>() is not null, wall );
		}
		else if ( target is not null )
		{
			var damage = new DamageInfo( 15, owner, GameObject ) { Origin = WorldPosition, Position = collision.Contact.Point, Impulse = Body.Mass * velocity };
			damage.Tags.Add( "blunt" );
			target.OnDamage( damage );
			if ( target is Component victim && victim.IsValid() && (victim is Sandbox.Npcs.BaseNpc || victim.GetComponent<PlayerController>().IsValid()) )
				Npcs.MountedPawn.NoticeCatImpact( victim.GameObject, owner, collision.Contact.Point, NoticeRange );
		}
		if ( !explosive ) PlayImpact( collision.Contact.Point, collision.Contact.Normal );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayImpact( Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		ImpactEffect.Clone( position, Rotation.LookAt( normal ) );
		Splat.Place( position, normal );
	}

	void Explode( bool pawn, bool wall )
	{
		var blast = GrenadeExplosion.Clone( WorldPosition );
		blast.GetComponent<Explosion>().Ignite( owner, pawn, wall );
		blast.NetworkSpawn();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayWallHit( Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		Sound.Play( BounceSound, position );
		Splat.Place( position, normal );
	}
}
