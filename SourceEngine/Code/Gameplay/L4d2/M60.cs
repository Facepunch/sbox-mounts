namespace Source1.L4d2;

public sealed class M60 : MagazineFirearm
{
	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost && Clip1 == 0 && Inventory.IsValid() ) Inventory.Drop( this );
	}

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		Clip1 != 0 && base.OnCanPickup( inventory );

	protected override bool OnDrop()
	{
		if ( !base.OnDrop() ) return false;
		if ( Clip1 == 0 ) GameObject.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
		return true;
	}
}
