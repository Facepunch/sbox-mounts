using GoldSrc.HalfLife;

namespace GoldSrc.ConditionZeroDeletedScenes;

[Hide]
public sealed class CampaignTripmine : PlacedCharge
{
	internal override bool PlayArmingSounds => false;
	internal override (float Width, Color Tint) TripBeamStyle => (0.2f, new Color32( 128, 128, 128, 64 ));

	internal override void OnMineTriggered() => EffectsMount?.NpcAudio.Emit( "ambience/trip_cord.wav", WorldPosition );
}
