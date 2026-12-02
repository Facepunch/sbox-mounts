using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Title( "AK-47" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "ak47", "762nato", 90, WeaponBucket.Primary, 7, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroAk47 : Ak47Weapon;

[Title( "AUG" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "aug", "556nato", 90, WeaponBucket.Primary, 9, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroAug : AugWeapon;

[Title( "AWP" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "awp", "338magnum", 30, WeaponBucket.ShotgunOrPrecision, 3, SelectionBucket = 0, Weight = 30, Mount = "czero" )]
public sealed class ConditionZeroAwp : AwpWeapon;

[Title( "Desert Eagle" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "deagle", "50ae", 35, WeaponBucket.Sidearm, 3, SelectionBucket = 1, Weight = 7, Mount = "czero" )]
public sealed class ConditionZeroDesertEagle : DesertEagleWeapon;

[Title( "Dual Berettas" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "elite", "9mm", 120, WeaponBucket.Sidearm, 4, SelectionBucket = 1, Weight = 5, Mount = "czero" )]
public sealed class ConditionZeroElite : EliteWeapon;

[Title( "FAMAS" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "famas", "556nato", 90, WeaponBucket.Primary, 6, SelectionBucket = 0, Weight = 75, Mount = "czero" )]
public sealed class ConditionZeroFamas : FamasWeapon;

[Title( "Five-SeveN" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "fiveseven", "57mm", 100, WeaponBucket.Sidearm, 5, SelectionBucket = 1, Weight = 5, Mount = "czero" )]
public sealed class ConditionZeroFiveSeven : FiveSevenWeapon;

[Title( "Flashbang" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "flashbang", "flashbang", 2, WeaponBucket.Explosive, 1, SelectionBucket = 3, Weight = 1, Mount = "czero" )]
public sealed class ConditionZeroFlashbang : FlashbangWeapon;

[Title( "G3SG1" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "g3sg1", "762nato", 90, WeaponBucket.ShotgunOrPrecision, 4, SelectionBucket = 0, Weight = 30, Mount = "czero" )]
public sealed class ConditionZeroG3sg1 : G3sg1Weapon;

[Title( "Galil" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "galil", "556nato", 90, WeaponBucket.Primary, 5, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroGalil : GalilWeapon;

[Title( "Glock-18" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "glock18", "9mm", 120, WeaponBucket.Sidearm, 0, SelectionBucket = 1, Weight = 5, Mount = "czero" )]
public sealed class ConditionZeroGlock18 : Glock18Weapon;

[Title( "HE Grenade" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "hegrenade", "hegrenade", 1, WeaponBucket.Explosive, 0, SelectionBucket = 3, Weight = 2, Mount = "czero" )]
public sealed class ConditionZeroHeGrenade : HeGrenadeWeapon;

[Title( "Knife" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "knife", null, 0, WeaponBucket.Melee, 0, SelectionBucket = 2, Weight = 0, Mount = "czero" )]
public sealed class ConditionZeroKnife : KnifeWeapon;

[Title( "M249" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "m249", "556natobox", 200, WeaponBucket.Primary, 11, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroM249 : M249Weapon;

[Title( "M3" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "m3", "buckshot", 32, WeaponBucket.ShotgunOrPrecision, 0, SelectionBucket = 0, Weight = 20, Mount = "czero" )]
public sealed class ConditionZeroM3 : M3Weapon;

[Title( "M4A1" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "m4a1", "556nato", 90, WeaponBucket.Primary, 8, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroM4a1 : M4a1Weapon;

[Title( "MAC-10" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "mac10", "45acp", 100, WeaponBucket.Primary, 0, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroMac10 : Mac10Weapon;

[Title( "MP5 Navy" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "mp5", "9mm", 120, WeaponBucket.Primary, 2, ClassName = "mp5navy", SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroMp5Navy : Mp5NavyWeapon;

[Title( "P228" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "p228", "357sig", 52, WeaponBucket.Sidearm, 2, SelectionBucket = 1, Weight = 5, Mount = "czero" )]
public sealed class ConditionZeroP228 : P228Weapon;

[Title( "P90" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "p90", "57mm", 100, WeaponBucket.Primary, 4, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroP90 : P90Weapon;

[Title( "Scout" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "scout", "762nato", 90, WeaponBucket.ShotgunOrPrecision, 2, SelectionBucket = 0, Weight = 30, Mount = "czero" )]
public sealed class ConditionZeroScout : ScoutWeapon;

[Title( "SG 550" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "sg550", "556nato", 90, WeaponBucket.ShotgunOrPrecision, 5, SelectionBucket = 0, Weight = 30, Mount = "czero" )]
public sealed class ConditionZeroSg550 : Sg550Weapon;

[Title( "SG 552" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "sg552", "556nato", 90, WeaponBucket.Primary, 10, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroSg552 : Sg552Weapon;

[Title( "Smoke Grenade" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "smokegrenade", "smokegrenade", 1, WeaponBucket.Explosive, 2, SelectionBucket = 3, Weight = 1, Mount = "czero" )]
public sealed class ConditionZeroSmokeGrenade : SmokeGrenadeWeapon;

[Title( "TMP" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "tmp", "9mm", 120, WeaponBucket.Primary, 1, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroTmp : TmpWeapon;

[Title( "UMP45" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "ump45", "45acp", 100, WeaponBucket.Primary, 3, SelectionBucket = 0, Weight = 25, Mount = "czero" )]
public sealed class ConditionZeroUmp45 : Ump45Weapon;

[Title( "USP" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "usp", "45acp", 100, WeaponBucket.Sidearm, 1, SelectionBucket = 1, Weight = 5, Mount = "czero" )]
public sealed class ConditionZeroUsp : UspWeapon;

[Title( "XM1014" ), Category( "Counter-Strike: Condition Zero" )]
[WeaponPickup( "xm1014", "buckshot", 32, WeaponBucket.ShotgunOrPrecision, 1, SelectionBucket = 0, Weight = 20, Mount = "czero" )]
public sealed class ConditionZeroXm1014 : Xm1014Weapon;
