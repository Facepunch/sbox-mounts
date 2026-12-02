namespace Source1.Bgt;

public sealed class RemoteMineWeapon : ThrownWeapon
{
	protected override Projectile.Kinds Kind => Projectile.Kinds.BgtRemoteMine;
	protected override string Replacement => "mount://bgt/entities/weapons/remote_detonator.prefab";
}

public class Detonator : Weapon
{
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		Activate();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Activate()
	{
		WeaponModel?.OnAttack();
		PostWeaponEvent( WeaponEvents.Attack );
		Sounds.PlayWeaponSound( this, "single_shot" );
		if ( Networking.IsHost ) ActivateDevices();
	}

	protected virtual void ActivateDevices()
	{
		foreach ( var mine in Scene.GetAllComponents<RemoteMine>().Where( m => m.Attacker == AttackInstigator ).ToArray() )
			mine.Detonate();
	}
}

[WeaponProjectile( Projectile.Kinds.BgtRemoteMine, Model = "models/weapons/w_models/w_bomb.mdl" )]
public sealed class RemoteMine : ThrownProjectile
{
	protected override float Lifetime => 300000;

	internal void Detonate() => Explode( particle: "standard_explosion", sound: "Weapon_ProximityMine.Explode" );
}
