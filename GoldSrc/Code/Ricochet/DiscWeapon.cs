using GoldSrc.HalfLife;

namespace GoldSrc.Ricochet;

[Title( "Disc" ), Category( "Ricochet" )]
[WeaponPickup( "disc", "disc", 3, WeaponBucket.Primary, 0, PickupModel = "disc", Mount = "ricochet" )]
public sealed class DiscWeapon : ProjectileWeapon
{
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	internal override string ShotSequence => "throw1";
	internal override string ShotSound => "weapons/cbar_miss1.wav";

	internal override void Configure()
	{
		HoldType = WeaponHolds.Throwable;
		UsesClips = false;
		StartingAmmo = Definition.Limit;
		PrimaryDelay = SecondaryDelay = 0.5f;
	}

	public override bool HasSecondaryAmmo() => Ammo1 >= Definition.Limit;
	public override void SecondaryAttack() => ThrowHard( AimRay );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ThrowHard( Ray ray ) => TryLaunch( ray, ReleaseHard );

	bool ReleaseHard( Ray ray )
	{
		if ( !HasSecondaryAmmo() || !TakePrimaryAmmo( Definition.Limit - 1 ) ) return false;
		return Throw( ray, true );
	}

	internal override bool Release( Ray ray ) => Throw( ray, false );

	bool Throw( Ray ray, bool hard )
	{
		var forward = Rotation.FromYaw( ray.Forward.EulerAngles.yaw ).Forward;
		var center = HalfLife.Npc.TargetHullCenter( Owner.GameObject );
		var start = Vector3.Lerp( center, Owner.EyePosition, 0.25f ) + forward * 16;
		var model = hard ? "disc_hard" : "disc";
		var disc = NpcProjectile.Fire<Disc>( Owner.GameObject, $"mount://ricochet/ricochet/models/{model}.mdl.vmdl",
			hard ? 100 : 0, null, start, forward, Disc.Speed );
		disc.Inventory = Inventory;
		disc.Ammo = PrimaryAmmoType;
		disc.Cost = hard ? Definition.Limit : 1;
		return true;
	}
}
