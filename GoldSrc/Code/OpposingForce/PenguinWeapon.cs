using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Penguins" ), Category( "Opposing Force" )]
[WeaponPickup( "penguin", "penguins", 9, WeaponBucket.Explosive, 5, PickupModel = "w_penguinnest", Mount = "opfor", SelectionBucket = 4, Weight = 5 )]
public sealed class PenguinWeapon : ClassicSnarkWeapon
{
	internal override string CreaturePrefab => "mount://opfor/entities/npcs/monster_penguin.prefab";
	internal override float RedrawDelay => 0.8f;
	internal override float? IdleAfterShot => RedrawDelay;

	internal override void Configure()
	{
		base.Configure();
		StartingAmmo = 3;
		PrimaryDelay = 1.9f;
	}

	internal override bool TryAimThrow( Ray ray, out Vector3 position, out Vector3 direction ) =>
		TryAimLegacyThrow( ray, out position, out direction, crouchedHeight: 36 );
}
