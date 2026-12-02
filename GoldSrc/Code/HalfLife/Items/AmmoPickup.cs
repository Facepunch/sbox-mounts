namespace GoldSrc.HalfLife;

[Hide]
public class AmmoPickup : BaseAmmoPickup, Component.ITriggerListener
{
	[Property] public string SoundMount { get; set; } = "hl1";
	[Property] public string PickupSound { get; set; } = "items/9mmclip1.wav";

		[Property] public bool RespawnInMultiplayer { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( ChangeAvailability ) )] private TimeUntil? RespawnAt { get; set; }
	[Property] public int MultiplayerBonus { get; set; }

	internal static GameObject Create( Transform transform, Model model, BaseAmmoResource ammo, int amount, string title, int multiplayerBonus = 0 )
	{
		var go = new GameObject( false, title );
		go.Tags.Add( "prop", "removable" );
		go.WorldTransform = transform;
		go.AddComponent<ModelRenderer>().Model = model;
		var collider = go.AddComponent<BoxCollider>();
		collider.Center = model.Bounds.Center;
		collider.Scale = model.Bounds.Size;
		go.AddComponent<Rigidbody>();
		var pickup = go.AddComponent<AmmoPickup>();
		pickup.DisplayName = title;
		pickup.AmmoType = ammo;
		pickup.Amount = amount;
		pickup.MultiplayerBonus = multiplayerBonus;
		var trigger = go.AddComponent<BoxCollider>();
		trigger.IsTrigger = true;
		trigger.Center = collider.Center;
		trigger.Scale = collider.Scale + new Vector3( 24, 24, 12 );
		go.Enabled = true;
		return go;
	}

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		var inventory = other.GetComponentInParent<PlayerController>()?.GameObject.GetComponentInChildren<BaseInventoryComponent>();
		if ( inventory?.PickupMode == BaseInventoryComponent.PickupBehaviour.Touch ) inventory.Add( this );
	}

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) => !RespawnAt.HasValue && base.OnCanPickup( inventory );

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var amount = Maps.MapState.SoloCampaign ? Amount : Amount + MultiplayerBonus;
		if ( RespawnAt.HasValue || AmmoType is null || inventory.GiveAmmo( AmmoType, amount ) <= 0 ) return false;

		if ( Sandbox.Mounting.Directory.Get( SoundMount ) is GameMount mount )
			mount.NpcAudio.Emit( PickupSound, WorldPosition );
		if ( RespawnInMultiplayer && !Maps.MapState.SoloCampaign ) RespawnAt = 20;
		else GameObject.Destroy();
		return false;
	}

	protected override void OnFixedUpdate()
	{
		if ( RespawnAt is not { } remaining || remaining > 0 || !Networking.IsHost ) return;
		RespawnAt = null;
		if ( Sandbox.Mounting.Directory.Get( SoundMount ) is GameMount mount )
			mount.NpcAudio.Emit( "items/suitchargeok1.wav", WorldPosition, pitch: 1.5f );
	}

	private void ChangeAvailability( TimeUntil? previous, TimeUntil? next )
	{
		if ( GetComponent<Rigidbody>( true ) is { } body ) body.Enabled = !next.HasValue;
		foreach ( var collider in GetComponents<Collider>( true ) ) collider.Enabled = !next.HasValue;
		if ( GetComponent<ModelRenderer>( true ) is { } renderer ) renderer.Enabled = !next.HasValue;
	}
}
