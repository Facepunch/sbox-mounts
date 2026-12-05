using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Gluon Gun" ), Category( "Crack-Life: Campaign Mode" )]
[WeaponPickup( "egon", "uranium", 999, WeaponBucket.Primary, 2, SelectionBucket = 3, Weight = 20, Mount = "clcampaign" )]
public sealed class CampaignGluonGun : ClassicGluonGun
{
	internal override void Configure()
	{
		base.Configure();
		StartingAmmo = 999;
		Ballistics = Ballistics with { Damage = 666 };
	}
}
