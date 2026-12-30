using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Title( "HE Grenade" ), Category( "Counter-Strike" )]
[WeaponPickup( "hegrenade", "hegrenade", 1, WeaponBucket.Explosive, 0, SelectionBucket = 3, Weight = 2, Mount = "cstrike" )]
public sealed class HeGrenade : CounterStrikeGrenadeWeapon
{
	internal override void ThrowGrenade( Vector3 origin, Vector3 velocity ) =>
		HeGrenadeProjectile.Throw( Owner.GameObject, origin, velocity, ContentMount );
}
