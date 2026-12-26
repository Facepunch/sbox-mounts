using System;

namespace EvolutionEngine;

/// <summary>Restores something for the first player to touch it who needs it.</summary>
[Title( "Restore Pickup" ), Category( "Warframe" )]
public sealed class RestorePickup : Component, Component.ICollisionListener
{
	public enum Kinds { Health, Armour, Ammo, AllAmmo }

	[Property] public Kinds Kind { get; set; }
	[Property] public float Amount { get; set; }
	/// <summary>The type of ammo in a box of <see cref="Kinds.Ammo"/>.</summary>
	[Property] public string AmmoPath { get; set; }

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		var player = collision.Other.GameObject?.Root.GetComponent<PlayerController>();
		if ( !player.IsValid() || !GiveTo( player.GameObject ) ) return;
		PlayPickupSound();
		GameObject.Destroy();
	}

	/// <summary>Returns false if the player has no use for it.</summary>
	bool GiveTo( GameObject player )
	{
		// Dead players keep their body for a moment.
		if ( EntityEffects.HealthOf( player ) is not { Health: > 0 } health ) return false;
		switch ( Kind )
		{
			case Kinds.Health:
				if ( health.Health >= health.MaxHealth ) return false;
				health.Health = Math.Min( health.MaxHealth, health.Health + Amount );
				return true;
			case Kinds.Armour:
				if ( EntityEffects.ArmourOf( player ) is not { } armour || armour.Armour >= armour.MaxArmour ) return false;
				armour.Armour = Math.Min( armour.MaxArmour, armour.Armour + Amount );
				return true;
			case Kinds.Ammo:
				return player.GetComponent<BaseInventoryComponent>() is { } holder && ResourceLibrary.Get<BaseAmmoResource>( AmmoPath ) is { } type && holder.GiveAmmo( type, (int)Amount ) > 0;
			case Kinds.AllAmmo:
				if ( player.GetComponent<BaseInventoryComponent>() is not { } inventory ) return false;
				var types = inventory.Items.OfType<BaseCombatWeapon>().Select( x => x.PrimaryAmmoType ).Where( x => x is not null ).Distinct().ToList();
				return types.Sum( x => inventory.GiveAmmo( x, (int)Amount ) ) > 0;
			default:
				return false;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPickupSound()
		=> EntityEffects.PlaySound( WorldPosition, Kind is Kinds.Ammo or Kinds.AllAmmo ? "sounds/weapons/ammo_pickup.sound" : "sounds/equip_health.sound" );
}
