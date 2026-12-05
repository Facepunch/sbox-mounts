using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class ScriptedWeapon : MapEntity
{
	[Property] public string PickupPath { get; set; }
	[Property] public bool Remove { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger || !activator.IsValid() ||
			activator.GetComponentInParent<PlayerController>() is not { } player ||
			player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;

		if ( !Remove )
		{
			inventory.Pickup( PickupPath );
			if ( !inventory.ActiveItem.IsValid() ) inventory.SwitchToBest();
			return;
		}

		var weapon = inventory.Items.OfType<StudioWeapon>().FirstOrDefault( item =>
			PickupPath == $"mount://{item.Definition.Mount}/{item.Definition.PrefabPath}" );
		if ( weapon.IsValid() ) inventory.Remove( weapon );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
