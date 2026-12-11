using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Hide]
public abstract class FlashbangWeapon : CounterStrikeGrenadeWeapon
{
	internal override void ThrowGrenade( Vector3 origin, Vector3 velocity ) =>
		FlashbangProjectile.Throw( Owner.GameObject, origin, velocity, ContentMount );
}
