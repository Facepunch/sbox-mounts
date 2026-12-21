namespace Quake.Mods.Copper;

public sealed class ArtifactPickup : MapPickup
{
	[Property] public Artifact Kind { get; set; }
	[Property] public string PickupSound { get; set; }
	[Property] public string WarningSound { get; set; }
	[Property] public string EffectSound { get; set; }
	[Property] public string EyesPath { get; set; }

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		var player = inventory.GetComponentInParent<PlayerController>();
		Powerup.Grant( player, Kind, WarningSound, EffectSound, EyesPath );
		if ( PickupSound is not null ) MapAudio.Play( PickupSound, player.WorldPosition );
		return true;
	}
}
