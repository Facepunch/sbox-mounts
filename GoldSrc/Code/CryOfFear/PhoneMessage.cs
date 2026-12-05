using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

/// <summary>trigger_cofmobile sends an authored message to each player's phone.</summary>
[Hide]
public sealed class PhoneMessage : MapEntity
{
	[Property] public int Screen { get; set; }
	[Property] public bool Silent { get; set; }
	[Property] public bool LowBattery { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;

		foreach ( var phone in PhoneNotifications.GetPhones( Scene ) )
			phone.ReceiveMessage( Screen, Silent, LowBattery );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
