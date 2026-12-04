namespace Source1.L4d2;

public sealed class BileJar : L4d.SurvivorGrenade
{
	// Retail releases the jar six simulation ticks into the throw; the model has no release event.
	internal override WeaponClips ConfigureThrow( Model model, WeaponClips clips ) =>
		clips with { PrimaryThrow = clips.PrimaryThrow with { Delay = 0.2f } };

	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius ) =>
		Projectile.Spawn<BileJarProjectile>( attacker, MountContent.OfWeapon( this ), origin, velocity, 0, 0, ProjectileModel, weapon: this );
}

public sealed class BileJarProjectile : L4d.ThrownGrenade, Component.ICollisionListener
{
	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || collision.Other.GameObject.Root == LaunchIgnoreRoot?.Root ) return;
		Shatter( collision.Contact.Point, MountName );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Shatter( Vector3 point, string mount )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "vomit_jar", new Transform( point ), mount );
		if ( Sounds.Sound( "CedaJar.Explode", mount ) is { } sound ) Sound.Play( sound, point );
	}
}
