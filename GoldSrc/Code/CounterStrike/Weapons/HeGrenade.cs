using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Hide]
public abstract class HeGrenadeWeapon : CounterStrikeGrenadeWeapon
{
	internal override void ThrowGrenade( Vector3 origin, Vector3 velocity ) =>
		HeGrenadeProjectile.Throw( Owner.GameObject, origin, velocity, ContentMount );
}
