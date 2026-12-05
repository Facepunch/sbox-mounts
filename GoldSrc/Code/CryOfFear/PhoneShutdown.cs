using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class PhoneShutdown : MapEntity
{
	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;

		var player = activator?.GetComponentInParent<PlayerController>()
			?? Scene.GetAllComponents<PlayerController>().FirstOrDefault();
		var inventory = player?.GetComponentInChildren<BaseInventoryComponent>();
		inventory?.Items.OfType<MobilePhone>().FirstOrDefault()?.DisableBattery();
	}
}
