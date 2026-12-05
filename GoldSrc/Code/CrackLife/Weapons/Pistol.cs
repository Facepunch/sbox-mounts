using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "9mm Handgun" ), Category( "Crack-Life: Campaign Mode" )]
[WeaponPickup( "9mmhandgun", "9mm", 250, WeaponBucket.Sidearm, 0, SelectionBucket = 1, Weight = 10, Mount = "clcampaign" )]
public sealed class CampaignPistol : CrackLifePistol;

[Hide]
public abstract class CrackLifePistol : ClassicPistol
{
	internal override bool CanIdle => true;
	internal override string WorldModelPath => "models/p__9mmhandgun.mdl";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	internal override string ShotSequence => "shoot";
	internal override string ReloadSequence => "reload";
}
