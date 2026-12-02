using GoldSrc.HalfLife;

namespace GoldSrc.ScientistSlaughterhouse;

[Title( "Crowbar" ), Category( "Scientist Slaughterhouse" )]
[WeaponPickup( "crowbar", null, 0, WeaponBucket.Melee, 0, SelectionBucket = 0, Weight = 0, Mount = "ssh" )]
public sealed class Crowbar : ClassicCrowbar;
