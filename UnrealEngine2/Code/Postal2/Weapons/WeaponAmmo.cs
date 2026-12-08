using Sandbox;

namespace UnrealEngine2.Postal2;

public class WeaponAmmo : BaseAmmoResource
{
	public int MultiplayerCapacity { get; set; }

	public override int MaxReserve
	{
		get => MultiplayerCapacity > 0 && Networking.IsActive ? MultiplayerCapacity : base.MaxReserve;
		set => base.MaxReserve = value;
	}
}
