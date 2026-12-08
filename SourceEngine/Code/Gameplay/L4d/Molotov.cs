namespace Source1.L4d;

public sealed class Molotov : SurvivorGrenade
{
	protected override (string Attachment, string Particle, string Extra, string Loop) HeldEffects( bool firstPerson ) =>
		firstPerson ? ("Wick", "weapon_molotov_fp", "weapon_molotov_fp_wick", "Molotov.IdleLoop")
			: ("Wick", "weapon_molotov_held", null, "Molotov.IdleLoop");
}

[WeaponProjectile( Projectile.Kinds.L4dMolotov, Model = "models/w_models/weapons/w_eq_molotov.mdl" )]
public sealed class MolotovProjectile : ThrownGrenade, Component.ICollisionListener
{
	protected override void AttachTrail( Vector3 tail )
	{
		MountedEffects.Attach( "weapon_molotov_thrown", Renderer.GetAttachmentObject( "Wick" ), MountName );
		if ( Sounds.Sound( "Molotov.Throw", MountName ) is { } sound ) GameObject.PlaySound( sound );
	}

	public void OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || collision.Other.GameObject.Root == LaunchIgnoreRoot?.Root ) return;
		var point = collision.Contact.Point;
		var normal = collision.Contact.Normal;
		if ( normal.Dot( WorldPosition - point ) < 0 ) normal = -normal;
		var origin = point + normal * 2;
		if ( !SourceWaterMap.IsUnderwater( Scene, origin ) )
		{
			var floor = Scene.Trace.Ray( origin, origin + Vector3.Down * 128 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( floor.Hit && floor.Normal.z > 0.5f )
				GroundFire.Ignite<Inferno>( floor.EndPosition + Vector3.Up, Attacker, MountName );
		}
		GameObject.Destroy();
	}
}
