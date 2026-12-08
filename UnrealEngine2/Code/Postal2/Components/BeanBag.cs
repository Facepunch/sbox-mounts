using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class BeanBag : Component
{
	BeanBagLauncher launcher;
	GameObject attacker;
	Vector3 velocity, acceleration;
	float radius, damage, force;
	TimeUntil expiry;
	string bodySound, wallSound;
	[Property] public GameObject ImpactPuff { get; set; }

	internal void Launch( BeanBagLauncher weapon, GameObject shooter, Vector3 initialVelocity )
	{
		launcher = weapon;
		attacker = shooter;
		velocity = initialVelocity;
		acceleration = weapon.Acceleration;
		radius = weapon.Radius;
		damage = Networking.IsActive ? weapon.MultiplayerDamage : weapon.ImpactDamage;
		force = weapon.ImpactForce;
		expiry = weapon.Lifetime;
		bodySound = weapon.BodySoundPath;
		wallSound = weapon.WallSoundPath;
		ImpactPuff = weapon.ImpactPuff;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( expiry <= 0 ) { GameObject.Destroy(); return; }
		float dt = Time.Delta;
		var end = WorldPosition + (velocity + acceleration * (0.5f * dt)) * dt;
		velocity += acceleration * dt;
		var trace = Scene.Trace.Ray( WorldPosition, end ).Radius( radius ).UseHitboxes().WithoutTags( "trigger" );
		if ( attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( attacker );
		var hit = trace.Run();
		WorldPosition = hit.EndPosition;
		WorldRotation = Rotation.LookAt( -velocity );
		if ( !hit.Hit ) return;
		bool flesh = hit.GameObject.GetComponentInParent<BaseNpc>() is not null || hit.GameObject.GetComponentInParent<PlayerController>() is not null;
		BaseCombatWeapon.ShootBullet( hit, damage, force, attacker, launcher.IsValid() ? launcher.GameObject : null, ["blunt"], hitboxTags: false );
		Impact( hit.HitPosition, flesh ? bodySound : wallSound, Game.Random.Float( 0.96f, 1.04f ) );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Impact( Vector3 position, string soundPath, float pitch )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( ImpactPuff.IsValid() ) ImpactPuff.Clone( position );
		if ( SoundFile.Load( soundPath ) is not { } sample ) return;
		var handle = Sound.PlayFile( sample, 1, pitch );
		if ( handle.IsValid() ) handle.Position = position;
	}
}
