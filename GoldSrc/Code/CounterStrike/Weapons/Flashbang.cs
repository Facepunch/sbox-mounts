using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Title( "Flashbang" ), Category( "Counter-Strike" )]
[WeaponPickup( "flashbang", "flashbang", 2, WeaponBucket.Explosive, 1, SelectionBucket = 3, Weight = 1, Mount = "cstrike" )]
public sealed class Flashbang : CounterStrikeGrenadeWeapon
{
	internal override void ThrowGrenade( Vector3 origin, Vector3 velocity ) =>
		FlashbangProjectile.Throw( Owner.GameObject, origin, velocity, ContentMount );
}
