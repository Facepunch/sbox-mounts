namespace Quake.Mods.Copper;

public sealed class Sigil : MapPickup
{
	[Property] public RuneProgress Progress { get; set; }
	[Property] public int ProgressFlags { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string Sound { get; set; }

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		if ( !Progress.IsValid() ) return false;
		Progress.Collect( ProgressFlags, false );
		var player = inventory.GetComponentInParent<PlayerController>();
		if ( !string.IsNullOrEmpty( Message ) ) MapSecrets.ShowMessage( Message, player.Network.Owner );
		if ( Sound is not null ) MapAudio.Play( Sound, player.WorldPosition );
		return true;
	}

	protected override void Collected() => SetAvailable( false );
}
