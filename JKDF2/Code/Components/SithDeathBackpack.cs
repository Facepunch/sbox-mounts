using System;
using System.Collections.Generic;
using System.Linq;

namespace SithEngine;

/// <summary>
/// JKDF2 multiplayer death backpack (+backpack / pow_backpack.cog).
/// Drops on player death when DropDeathBackpack is enabled on the Character prefab,
/// storing carried Sith weapons (excluding Fists) and positive Sith ammo reserves.
/// </summary>
[Title( "Sith Death Backpack" )]
[Category( "Sith Engine" )]
[Icon( "backpack" )]
[Library( "sith_death_backpack" )]
public sealed class SithDeathBackpack : Component
{
	private readonly List<string> _weaponPrefabUrls = new();
	private readonly Dictionary<string, int> _ammoAmounts = new( StringComparer.OrdinalIgnoreCase );
	private bool _collected;
	private TimeSince _age;

	public void PopulateFromInventory( BaseInventoryComponent inv )
	{
		_weaponPrefabUrls.Clear();
		_ammoAmounts.Clear();

		if ( !inv.IsValid() )
			return;

		foreach ( var item in inv.Items )
		{
			if ( item is not SithWeapon sw || sw is SithFists )
				continue;

			var url = SithWeaponCatalog.GetPrefabUrl( sw.GetType() );
			if ( !string.IsNullOrWhiteSpace( url ) && !_weaponPrefabUrls.Contains( url ) )
				_weaponPrefabUrls.Add( url );
		}

		foreach ( var ammoPath in SithWeaponCatalog.AllAmmoPaths )
		{
			if ( GameResource.Load<BaseAmmoResource>( ammoPath ) is not { } ammoRes )
				continue;

			int amt = inv.GetAmmo( ammoRes );
			if ( amt > 0 && amt != int.MaxValue )
				_ammoAmounts[ammoPath] = amt;
		}
	}

	public bool HasContents => _weaponPrefabUrls.Count > 0 || _ammoAmounts.Count > 0;

	protected override void OnStart()
	{
		_age = 0f;
	}

	protected override void OnUpdate()
	{
		if ( _collected || !Networking.IsHost || _age < 0.5f )
			return;

		var motion = Components.Get<SithPickupMotion>();
		if ( motion.IsValid() && motion.Mode == SithPickupMode.PhysicsProp )
			return;

		var pos = WorldPosition;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.IsValid() || player.GameObject.IsDestroyed )
				continue;

			if ( player.WorldPosition.DistanceSquared( pos ) > 42f * 42f )
				continue;

			if ( !IsPlayerAlive( player ) )
				continue;

			GrantToPlayer( player );
			_collected = true;
			var mount = Sandbox.Mounting.Directory.Get( "jkdf2" ) as SithMount;
			var url = mount?.FindSoundUrl( "bactapu1.wav" );
			if ( !string.IsNullOrWhiteSpace( url ) )
				SithPowerup.BroadcastPickupSound( url, player.GameObject, pos );
			GameObject.Destroy();
			return;
		}
	}

	private static bool IsPlayerAlive( PlayerController player )
	{
		if ( player.Components.Get<SithCharacter>() is { IsValid: true, Mannequin.IsPossessorDead: true } )
			return false;

		foreach ( var dmg in player.Components.GetAll<Component.IDamageable>() )
		{
			if ( dmg.MaxHealth > 0f && dmg.Health <= 0f )
				return false;
		}

		return true;
	}

	private void GrantToPlayer( PlayerController player )
	{
		var inv = player.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );
		if ( !inv.IsValid() )
			return;

		foreach ( var prefabUrl in _weaponPrefabUrls )
		{
			var prefab = GameObject.GetPrefab( prefabUrl );
			var templateWeapon = prefab?.GetComponent<SithWeapon>( true );
			if ( prefab is null || templateWeapon is null )
				continue;

			bool alreadyOwned = inv.Items.Any( item => item.Slot >= 0 && item.GetType() == templateWeapon.GetType() );
			if ( alreadyOwned )
				continue;

			var clone = prefab.Clone( new CloneConfig
			{
				Parent = inv.GameObject,
				StartEnabled = false
			} );

			if ( !clone.IsValid() )
				continue;

			clone.NetworkSpawn( false, inv.Network.Owner );
			if ( clone.GetComponent<SithWeapon>( true ) is { IsValid: true } weapon )
			{
				// Zero StartingAmmo so backpack ammo is granted cleanly from _ammoAmounts without doubling.
				weapon.StartingAmmo = 0;
				weapon.SuppressNextPickupSound = true;
				if ( !inv.Add( weapon ) )
					clone.Destroy();
			}
			else
			{
				clone.Destroy();
			}
		}

		foreach ( var (ammoPath, amount) in _ammoAmounts )
		{
			if ( amount <= 0 )
				continue;

			if ( GameResource.Load<BaseAmmoResource>( ammoPath ) is { } ammoRes )
				inv.GiveAmmo( ammoRes, amount );
		}
	}
}
