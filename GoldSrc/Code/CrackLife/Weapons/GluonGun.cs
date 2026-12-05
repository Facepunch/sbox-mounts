using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Gluon Gun" ), Category( "Crack-Life" )]
[WeaponPickup( "egon", "uranium", 100, WeaponBucket.Primary, 2, SelectionBucket = 3, Weight = 20, Mount = "cracklife" )]
public sealed class GluonGun : ClassicGluonGun
{
	internal override string ObserverEffectSprite => "shit";

	internal override void Configure()
	{
		base.Configure();
		Ballistics = Ballistics with { Damage = 9999 };
	}
}
