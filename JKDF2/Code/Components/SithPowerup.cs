using System;
using System.Linq;

namespace SithEngine;

public enum SithPickupMode
{
	[Title( "JK Pickup" )] JkPickup,
	[Title( "Hover" )] Hover,
	[Title( "Physics Prop" )] PhysicsProp
}

[Title( "Sith Powerup" )]
[Category( "Sith Engine" )]
[Icon( "auto_awesome" )]
[Library( "sith_powerup" )]
public sealed class SithPowerup : Component
{
	[Property] public string ItemId { get; set; }
	[Property] public string DisplayName { get; set; }
	[Property] public float HealAmount { get; set; }
	[Property] public float ShieldAmount { get; set; }
	[Property] public string AmmoPath { get; set; }
	[Property] public int AmmoAmount { get; set; }
	[Property] public string WeaponPrefabPath { get; set; }
	[Property] public string PickupSoundUrl { get; set; }
	[Property] public float MassKg { get; set; } = 2f;

	/// <summary>
	/// Seconds until a collected pickup comes back (JKDF2 multiplayer item respawn= template value).
	/// Zero removes the pickup for good, as for dropped or tool-spawned items.
	/// </summary>
	[Property] public float RespawnSeconds { get; set; }

	/// <summary>True while a respawning pickup is collected and waiting to come back.</summary>
	public bool IsAwaitingRespawn => _collected && RespawnSeconds > 0f;

	private SoundFile _pickupSound;
	private TimeUntil _respawnIn;
	private SithPickupMotion _motion;
	private bool _collected;

	protected override void OnStart()
	{
		if ( !string.IsNullOrWhiteSpace( PickupSoundUrl ) )
			_pickupSound = SoundFile.Load( PickupSoundUrl );

		_motion = Components.Get<SithPickupMotion>( FindMode.EverythingInSelf );
		if ( !_motion.IsValid() )
		{
			_motion = GameObject.AddComponent<SithPickupMotion>();
			_motion.MassKg = MassKg;
			_motion.Mode = SithPickupMode.JkPickup;
		}
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost )
			return;

		if ( _collected )
		{
			if ( RespawnSeconds > 0f && _respawnIn )
			{
				_collected = false;
				BroadcastCollectedState( false );
			}
			return;
		}

		if ( _motion.IsValid() && _motion.Mode == SithPickupMode.PhysicsProp )
			return;

		CheckPlayerPickup();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public static void BroadcastPickupSound( string soundUrl, GameObject playerGo, Vector3 fallbackPos )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( soundUrl ) )
			return;

		if ( playerGo.IsValid() )
		{
			var pc = playerGo.Components.GetInAncestorsOrSelf<PlayerController>();
			if ( pc.IsValid() )
			{
				bool isLocal = !pc.IsProxy;
				bool isFp = isLocal && !pc.ThirdPerson;
				SithMount.PlaySoundOnEntity( soundUrl, pc.GameObject, 1f, isLocal, isFp, 160f, 800f, Vector3.Up * 32f );
				return;
			}
		}

		SithMount.PlaySoundAtPosition( soundUrl, fallbackPos );
	}

	/// <summary>Hides a collected map pickup on every client until the host respawns it.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastCollectedState( bool collected )
	{
		foreach ( var renderer in Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			renderer.Enabled = !collected;

		foreach ( var collider in Components.GetAll<Collider>( FindMode.EverythingInSelfAndDescendants ) )
			collider.Enabled = !collected;

		if ( !collected && !Application.IsDedicatedServer && Sandbox.Mounting.Directory.Get( "jkdf2" ) is SithMount mount )
			SithMount.PlaySoundAtPosition( mount.FindSoundUrl( "activate01.wav" ), WorldPosition );
	}

	private void CheckPlayerPickup()
	{
		var pos = WorldPosition;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.IsValid() || player.GameObject.IsDestroyed )
				continue;

			if ( player.WorldPosition.DistanceSquared( pos ) > 42f * 42f )
				continue;

			if ( !TryGrantToPlayer( player ) )
				continue;

			_collected = true;
			BroadcastPickupSound( PickupSoundUrl, player.GameObject, pos );
			if ( RespawnSeconds > 0f )
			{
				_respawnIn = RespawnSeconds;
				BroadcastCollectedState( true );
			}
			else
			{
				GameObject.Destroy();
			}
			return;
		}
	}

	private bool TryGrantToPlayer( PlayerController player )
	{
		bool grantedAnything = false;
		bool hasAnyGrantRule = !string.IsNullOrWhiteSpace( WeaponPrefabPath ) ||
			(!string.IsNullOrWhiteSpace( AmmoPath ) && AmmoAmount > 0) ||
			HealAmount > 0f || ShieldAmount > 0f;

		var inv = player.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );

		if ( !string.IsNullOrWhiteSpace( WeaponPrefabPath ) && inv.IsValid() )
		{
			var prefab = GameObject.GetPrefab( WeaponPrefabPath );
			var templateWeapon = prefab?.GetComponent<SithWeapon>( true );

			if ( prefab is not null && templateWeapon is not null )
			{
				bool alreadyOwned = inv.Items.Any( item => item.Slot >= 0 && item.GetType() == templateWeapon.GetType() );
				if ( !alreadyOwned )
				{
					var clone = prefab.Clone( new CloneConfig
					{
						Parent = inv.GameObject,
						StartEnabled = false
					} );

					if ( clone.IsValid() )
					{
						clone.NetworkSpawn( false, inv.Network.Owner );
						if ( clone.GetComponent<SithWeapon>( true ) is { IsValid: true } weapon )
						{
							if ( AmmoAmount > 0 )
								weapon.StartingAmmo = AmmoAmount;
							weapon.SuppressNextPickupSound = true;

							if ( inv.Add( weapon ) )
							{
								grantedAnything = true;
								if ( !inv.ActiveItem.IsValid() )
									inv.Switch( weapon );
							}
							else
							{
								clone.Destroy();
							}
						}
						else
						{
							clone.Destroy();
						}
					}
				}
				else if ( !string.IsNullOrWhiteSpace( AmmoPath ) && AmmoAmount > 0 &&
					GameResource.Load<BaseAmmoResource>( AmmoPath ) is { } ammoRes )
				{
					int cur = inv.GetAmmo( ammoRes );
					if ( cur != int.MaxValue && cur < ammoRes.MaxReserve )
					{
						inv.GiveAmmo( ammoRes, AmmoAmount );
						grantedAnything = true;
					}
				}
			}
		}
		else if ( !string.IsNullOrWhiteSpace( AmmoPath ) && AmmoAmount > 0 &&
			GameResource.Load<BaseAmmoResource>( AmmoPath ) is { } ammoRes && inv.IsValid() )
		{
			int cur = inv.GetAmmo( ammoRes );
			if ( cur != int.MaxValue && cur < ammoRes.MaxReserve )
			{
				inv.GiveAmmo( ammoRes, AmmoAmount );
				grantedAnything = true;
			}
		}

		if ( HealAmount > 0f || ShieldAmount > 0f )
		{
			foreach ( var dmg in player.Components.GetAll<Component.IDamageable>() )
			{
				if ( dmg is not Component comp || !comp.IsValid() || dmg.MaxHealth <= 0f )
					continue;

				var typeDesc = Game.TypeLibrary.GetType( comp.GetType() );
				if ( typeDesc is null )
					continue;

				if ( HealAmount > 0f && dmg.Health > 0f && dmg.Health < dmg.MaxHealth &&
					typeDesc.GetProperty( "Health" ) is { CanWrite: true } hpProp )
				{
					hpProp.SetValue( comp, MathF.Min( dmg.MaxHealth, dmg.Health + HealAmount ) );
					grantedAnything = true;
				}

				if ( ShieldAmount > 0f &&
					typeDesc.GetProperty( "Armour" ) is { CanWrite: true } armProp &&
					armProp.GetValue( comp ) is float curArm )
				{
					float maxArm = typeDesc.GetProperty( "MaxArmour" )?.GetValue( comp ) is float m && m > 0f ? m : 100f;
					if ( curArm < maxArm )
					{
						armProp.SetValue( comp, MathF.Min( maxArm, curArm + ShieldAmount ) );
						grantedAnything = true;
					}
				}
				break;
			}
		}

		// Pure decorative/key pickups with no stat rules still collect on touch.
		return grantedAnything || !hasAnyGrantRule;
	}
}
