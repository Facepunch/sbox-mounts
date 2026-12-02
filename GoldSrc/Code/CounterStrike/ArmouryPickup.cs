using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CounterStrike;

[Hide]
public sealed class ArmouryPickup : MapEntity, Component.ITriggerListener
{
	[Property] public string Weapon { get; set; }
	[Property] public int ReserveRounds { get; set; }
	[Property, Sync( SyncFlags.FromHost ), Change( nameof( Refresh ) )] public int Count { get; set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost )
		{
			var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * 256 )
				.WithTag( "world" ).Run();
			if ( floor.Hit && !floor.StartedSolid ) WorldPosition = floor.EndPosition;
		}
		Refresh( Count, Count );
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !CanTrigger || Count <= 0 ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || MapState.PlayerVitals( player ) is not { Health: > 0 } ||
			player.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;
		var prefab = GameObject.GetPrefab( Weapon );
		if ( prefab?.GetComponent<StudioWeapon>( true ) is not { } pickup ) return;

		if ( ReserveRounds > 0 && inventory.Items.OfType<StudioWeapon>().Any( weapon =>
			weapon.Definition.SelectionBucket == pickup.Definition.SelectionBucket && weapon.Definition.Mount == pickup.Definition.Mount ) ) return;
		if ( ReserveRounds == 0 )
		{
			if ( inventory.GetAmmo( pickup.PrimaryAmmoType ) >= pickup.MaxReserveAmmo ) return;
			if ( inventory.Items.Any( item => item.GetType() == pickup.GetType() ) )
			{
				if ( inventory.GiveAmmo( pickup.PrimaryAmmoType, 1 ) > 0 ) Count--;
				return;
			}
		}
		if ( inventory.Pickup( prefab ) is not StudioWeapon { IsValid: true } weapon ) return;
		if ( ReserveRounds > 0 ) inventory.GiveAmmo( weapon.PrimaryAmmoType, ReserveRounds );

		Count--;
		if ( !inventory.ActiveItem.IsValid() ) inventory.SwitchToBest();
	}

	void Refresh( int before, int after )
	{
		if ( GetComponent<ModelRenderer>( true ) is { } renderer ) renderer.Enabled = after > 0;
		if ( GetComponent<BoxCollider>( true ) is { } trigger ) trigger.Enabled = after > 0;
	}
}
