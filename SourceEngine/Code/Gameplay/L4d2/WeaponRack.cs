namespace Source1.L4d2;

public sealed class WeaponRack : Component, Component.IPressable
{
	[Property] public string WeaponPath { get; set; }

	bool IPressable.Press( IPressable.Event e )
	{
		TakeWeapon( e.Source?.GetComponentInParent<PlayerController>( true ) );
		return true;
	}

	[Rpc.Host]
	void TakeWeapon( PlayerController player )
	{
		if ( !player.IsValid() || (Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local)) ) return;
		var ray = player.EyeTransform.ForwardRay;
		var hit = Scene.Trace.Ray( ray.Position, ray.Project( player.ReachLength ) )
			.IgnoreGameObjectHierarchy( player.GameObject ).HitTriggers().Run();
		if ( hit.GameObject?.GetComponentInParent<WeaponRack>( true ) != this ) return;
		var inventory = player.GetComponent<BaseInventoryComponent>();
		var prefab = GameObject.GetPrefab( WeaponPath );
		if ( !inventory.IsValid() || !prefab.IsValid() || prefab.GetComponent<BaseInventoryItem>( true ) is not L4d.Firearm ) return;

		var primary = inventory.Items.OfType<L4d.Firearm>().Where( w => MountContent.OfWeapon( w ) == "l4d2"
			&& (w.PreferredSlot == (int)WeaponBucket.Primary || w.PreferredSlot == (int)WeaponBucket.ShotgunOrPrecision) );
		var held = primary.FirstOrDefault( w => w.GameObject.PrefabInstanceSource == WeaponPath )
			?? primary.FirstOrDefault( w => w == inventory.ActiveItem ) ?? primary.FirstOrDefault();
		var same = held.IsValid() && held.GameObject.PrefabInstanceSource == WeaponPath;
		if ( same && held.Clip1 >= held.ClipMaxSize && held.Ammo1 >= held.MaxReserveAmmo ) return;

		var slot = held?.Slot ?? -1;
		var previousActive = inventory.ActiveItem;
		if ( held.IsValid() )
		{
			inventory.Drop( held );
			if ( held.Inventory == inventory ) return;
		}
		if ( inventory.Pickup( prefab, slot ) is not L4d.Firearm fresh )
		{
			if ( held.IsValid() ) inventory.Add( held, slot );
			if ( previousActive != inventory.ActiveItem && (previousActive is null || previousActive.Inventory == inventory) )
				inventory.Switch( previousActive, allowHolster: true );
			return;
		}
		if ( same ) held.GameObject.Destroy();
		inventory.Switch( fresh );
	}
}
