using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class AmmoPickup : BaseAmmoPickup
{
	[Property] public int MultiplayerAmount { get; set; }

	protected override void OnStart()
	{
		base.OnStart();
		if ( Networking.IsActive ) Amount = MultiplayerAmount;
	}
}
