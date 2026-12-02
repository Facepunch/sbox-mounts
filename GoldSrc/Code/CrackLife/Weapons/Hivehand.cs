using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Hivehand" ), Category( "Crack-Life" )]
[WeaponPickup( "hgun", "hornets", 8, WeaponBucket.Primary, 3, ClassName = "hornetgun", SelectionBucket = 3, Weight = 10, Mount = "cracklife" )]
public sealed class Hivehand : CrackLifeHivehand;

[Hide]
public abstract class CrackLifeHivehand : ClassicHivehand
{
	internal override float RechargeInterval => 0.5f;
	internal override float EmptyPrimaryDelay => 0;
	internal override float EmptySecondaryDelay => 0;
}
