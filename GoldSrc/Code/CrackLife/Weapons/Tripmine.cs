using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Laser Tripmine" ), Category( "Crack-Life" )]
[WeaponPickup( "tripmine", "tripmines", 5, WeaponBucket.Explosive, 3, PickupModel = "v_tripmine", PreviewModel = "p_tripmine", SelectionBucket = 4, Weight = -10, Mount = "cracklife" )]
public sealed class Tripmine : ClassicTripmine;
