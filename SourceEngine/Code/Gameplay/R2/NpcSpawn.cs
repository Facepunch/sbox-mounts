using System;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// Where a Titanfall 2 map places an NPC at load (an npc_* entity that isn't a spawner): spawns its prefab when the game
/// starts, armed with the entity's additionalequipment when that names a weapon (auto_weapon_* placeholders keep the
/// prefab's default, as they're resolved per level by script). The host spawns it for everyone.
/// </summary>
[Title( "Titanfall 2 NPC Spawn" )]
[Category( "Titanfall 2" )]
[Icon( "person_add" )]
public sealed class NpcSpawn : Component
{
	[Property] public string Prefab { get; set; }
	[Property] public string Weapon { get; set; }

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost || GameObject.GetPrefab( Prefab ) is not { } prefab )
			return;
		var spawned = prefab.Clone( new CloneConfig { Transform = WorldTransform, StartEnabled = true } );
		if ( Weapon is { Length: > 0 } weapon && weapon.StartsWith( "mp_weapon_", StringComparison.OrdinalIgnoreCase )
			&& GameObject.GetPrefab( $"mount://r2/entities/weapons/{weapon}.prefab" ) is { } weaponPrefab
			&& spawned.GetComponent<BaseCombatNpc>() is { } npc )
			npc.ArmWith( weaponPrefab );
		// Spawned after its weapon, so the weapon goes out in the NPC's spawn snapshot.
		spawned.NetworkSpawn();
	}
}
