using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Tau Cannon" ), Category( "Crack-Life" )]
[WeaponPickup( "gauss", "uranium", 100, WeaponBucket.Primary, 1, SelectionBucket = 3, Weight = 20, Mount = "cracklife" )]
public sealed class GaussGun : CrackLifeGaussGun;

[Hide]
public abstract class CrackLifeGaussGun : ClassicGaussGun
{
	internal override void Configure()
	{
		base.Configure();
		Ballistics = Ballistics with { Damage = 50 };
	}
}
