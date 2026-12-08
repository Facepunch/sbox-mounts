using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class WeaponStrip : MapEntity
{
	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		var player = activator.IsValid() ? activator.GetComponentInParent<PlayerController>() : null;
		if ( !player.IsValid() && Connection.All.Count <= 1 )
			player = Scene.GetAllComponents<PlayerController>().FirstOrDefault();
		if ( !player.IsValid() || player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;

		foreach ( var item in inventory.Items.ToArray() )
			inventory.Remove( item );
		foreach ( var ammo in ResourceLibrary.GetAll<BaseAmmoResource>() )
			if ( inventory.GetAmmo( ammo ) > 0 ) inventory.SetAmmo( ammo, 0 );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
