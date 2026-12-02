using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Shotgun" ), Category( "Crack-Life: Campaign Mode" )]
[WeaponPickup( "shotgun", "buckshot", 200, WeaponBucket.ShotgunOrPrecision, 1, SelectionBucket = 2, Weight = 15, Mount = "clcampaign" )]
public sealed class CampaignShotgun : CrackLifeShotgun
{
	internal override float PelletDamage => CampaignBuckshotDamage;
}

[Hide]
public abstract class CrackLifeShotgun : PumpShotgun
{
	internal const float CampaignBuckshotDamage = 65;

	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;
	internal abstract float PelletDamage { get; }
	internal override (float Damage, int Pellets) ShellDamage => (PelletDamage, Deathmatch ? 4 : 6);
	internal override Vector2 PelletSpread => Deathmatch
		? new Vector2( DoubleShot ? 0.17365f : 0.08716f, 0.04362f )
		: base.PelletSpread;
}
