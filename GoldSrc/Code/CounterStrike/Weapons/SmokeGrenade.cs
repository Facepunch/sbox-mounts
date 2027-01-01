using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Title( "Smoke Grenade" ), Category( "Counter-Strike" )]
[WeaponPickup( "smokegrenade", "smokegrenade", 1, WeaponBucket.Explosive, 2, SelectionBucket = 3, Weight = 1, Mount = "cstrike" )]
public sealed class SmokeGrenade : CounterStrikeGrenadeWeapon
{
	internal override void ThrowGrenade( Vector3 origin, Vector3 velocity ) =>
		SmokeGrenadeProjectile.Throw( Owner.GameObject, origin, velocity, ContentMount );
}
