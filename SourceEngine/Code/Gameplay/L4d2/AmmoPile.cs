namespace Source1.L4d2;

public sealed class AmmoPile : Component, Component.IPressable
{
	bool IPressable.Press( IPressable.Event e )
	{
		Refill( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Refill( GameObject source )
	{
		var player = source?.Root.GetComponent<PlayerController>();
		if ( !player.IsValid() || (Rpc.Caller is not null && player.Network.Owner != Rpc.Caller) ) return;
		var eye = player.EyeTransform.Position;
		var point = GameObject.GetBounds().ClosestPoint( eye );
		if ( eye.Distance( point ) > player.ReachLength ) return;
		var trace = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
		if ( trace.Hit && trace.GameObject != GameObject && !trace.GameObject.IsDescendant( GameObject ) ) return;

		var inventory = player.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;
		foreach ( var item in inventory.Items )
		{
			if ( item is not L4d.Firearm gun || MountContent.OfWeapon( gun ) != "l4d2" || !gun.UsesAmmo ) continue;
			var ammo = gun.PrimaryAmmoType;
			if ( ammo is null || ammo.MaxReserve <= 0 ) continue;
			// A pile supplies a full reserve plus any rounds missing from the loaded magazine.
			var reserve = ammo.MaxReserve + System.Math.Max( 0, gun.ClipMaxSize - gun.Clip1 );
			if ( inventory.GetAmmo( ammo ) < reserve ) inventory.SetAmmo( ammo, reserve );
		}
	}
}
