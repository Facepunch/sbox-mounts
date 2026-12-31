using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Map objects (including the train) can be NetworkMode.Never. A host-spawned
// record carries their consumed slots to guests, including late joins.
public sealed class PickupRun : Component
{
	[Sync( SyncFlags.FromHost )] public MapInstance Map { get; set; }
	[Sync( SyncFlags.FromHost )] public int Level { get; set; }
	[Sync( SyncFlags.FromHost )] public ulong Taken { get; set; }
	[Sync( SyncFlags.FromHost )] public int ChallengePoints { get; set; }
	[Sync( SyncFlags.FromHost )] public int Objectives { get; set; }
	internal PickupSet World;

	internal static void Transfer( MapInstance map, int next, string destination )
	{
		if ( !Networking.IsHost ) return;
		foreach ( var run in map.Scene.GetAllComponents<PickupRun>() )
		{
			if ( run.Map != map ) continue;
			run.World = null;
			run.Level = next;
			run.Taken = 0;
			run.waiting = destination;
			run.elapsed = 0;
		}
	}

	string waiting;
	float elapsed;
	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || waiting == null ) return;
		if ( World.IsValid() ) { waiting = null; return; }
		if ( !Map.IsValid() || Map.MapName != waiting || (elapsed += Time.Delta) >= CampaignTransfer.LoadTimeout )
			GameObject.Destroy();
	}
}

internal static class PickupGrant
{
	internal static FootWeapon Find( BaseInventoryComponent inventory, int mode, FootWeapon exclude = null )
	{
		foreach ( var entry in inventory.Items )
			if ( entry is FootWeapon gun && gun != exclude && gun.Mode == mode ) return gun;
		return null;
	}

	internal static FootWeapon Grant( BaseInventoryComponent inventory, int mode )
	{
		string file = mode switch { 0 => "blaster", 1 => "pulse", 2 => "flame", 3 => "seekers", 4 => "stunner", 5 => "disruptor", _ => null };
		if ( file == null || Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount { HasWeapons: true } ) return null;
		return inventory.Pickup( $"mount://sote/entities/weapons/sote_{file}.prefab", -1 ) as FootWeapon;
	}

	internal static int Amount( int kind, int amount, int difficulty ) => kind switch
	{
		2 => amount < 15 ? (difficulty == 1 ? 5 : 10) : amount < 100 ? 20 : amount,
		13 or 14 => 35 - 5 * difficulty,
		15 => (difficulty & 1) == 0 ? 10 : 5,
		16 => 6 - difficulty,
		17 => difficulty == 1 ? 2 : 1,
		_ => 0
	};

	internal static bool Accept( PickupSpin item, PlayerController pc, Component.IDamageable health )
	{
		int amount = Amount( item.Kind, item.Amount, LevelData.PickupDifficulty );
		switch ( item.Kind )
		{
			case 2:
				if ( health.Health >= health.MaxHealth ) return false;
				health.Health = Math.Min( health.MaxHealth, health.Health + amount );
				return true;
			case 3:
				PickupProtection.Apply( pc, item.Amount );
				return true;
			case 4: // Sandbox retains its own respawn rules.
			case 8:
			case 11:
			case 21:
				return true;
			case >= 13 and <= 17:
				if ( !Networking.IsHost || pc.GetComponentInParent<BaseInventoryComponent>() is not {} inventory ) return false;
				int mode = item.Kind - 12;
				var gun = Find( inventory, mode );
				if ( gun.IsValid() ) return gun.Collect( amount );
				gun = Grant( inventory, mode );
				return gun.IsValid() && gun.Mode == mode;
			default:
				return false;
		}
	}
}

// Host-side damage events fire before the Sandbox player loses armour or HP.
public sealed class PickupProtection : Component, Component.IDamageable.IEvents
{
	PlayerController player;
	float until;
	MapInstance map;
	string level;

	internal static void Apply( PlayerController pc, int seconds )
	{
		foreach ( var active in pc.Scene.GetAllComponents<PickupProtection>() )
			if ( active.player == pc ) { active.until = Time.Now + seconds; return; }
		var obj = new GameObject( true, "SOTE invincibility" ) { NetworkMode = NetworkMode.Never };
		var shield = obj.AddComponent<PickupProtection>();
		shield.player = pc;
		foreach ( var instance in pc.Scene.GetAllComponents<MapInstance>() )
		{
			shield.map = instance;
			shield.level = instance.MapName;
			break;
		}
		shield.until = Time.Now + seconds;
	}

	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent hit )
	{
		if ( player.IsValid() && hit.Victim == player.GameObject && Time.Now < until ) hit.Cancelled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !player.IsValid() || !player.Active || Time.Now >= until ||
			(level != null && (!map.IsValid() || map.MapName != level)) ||
			player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) GameObject.Destroy();
	}
}
