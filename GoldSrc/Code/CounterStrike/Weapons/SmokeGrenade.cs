using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Hide]
public abstract class SmokeGrenadeWeapon : CounterStrikeGrenadeWeapon
{
	internal override void ThrowGrenade( Vector3 origin, Vector3 velocity ) =>
		SmokeGrenadeProjectile.Throw( Owner.GameObject, origin, velocity, ContentMount );
}
