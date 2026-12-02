using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Laser Tripmine" ), Category( "Crack-Life: Campaign Mode" )]
[WeaponPickup( "tripmine", "tripmines", 5, WeaponBucket.Explosive, 3, PickupModel = "v_tripmine", PreviewModel = "p_tripmine", SelectionBucket = 4, Weight = -10, Mount = "clcampaign" )]
public sealed class CampaignTripmine : ClassicTripmine;
