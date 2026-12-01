using System;
using Sandbox.Npcs;

namespace Source1.Vtmb;

[Library]
public static class Npcs
{
	internal const string Pedestrian = "pedestrian";
	internal const string Zombie = "zombie";
	internal const string Runner = "tzimisce_runner";
	internal const string Creation = "tzimisce_creation";
	internal const string Headclaw = "tzimisce_headclaw";
	internal const string Dog = "guard_dog";
	internal const string Rat = "rat";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return Actor( Pedestrian, "Bloodlines Pedestrian", "npc/common/citizen/male2/male_citizen_2", "idle01", 50, 0, 32, 72 );
		yield return Actor( Zombie, "Bloodlines Zombie", "monster/undead/male/undead_male", "Idle", 50, 15, 32, 72, "Claw1" );
		yield return Actor( Runner, "Tzimisce Head Runner", "monster/tzimisce/creation3/tzim3", "tzim3_idle", 56, 12, 24, 28, "attack_dog" );
		yield return Actor( Creation, "Tzimisce Creation", "monster/tzimisce/creation1/creation1_full", "Whole_Idle", 270, 25, 48, 72, "Whole_Attack01", 3003 );
		yield return Actor( Headclaw, "Tzimisce Headclaw", "monster/tzimisce/creation2/creation2_full", "Idle", 140, 20, 32, 42, "Attack1" );
		yield return Actor( Dog, "Guard Dog", "monster/dog/guard/dog_guard", "guardDog_idle", 60, 10, 32, 32, "guardDog_attack", melee: true );
		yield return Actor( Rat, "Rat", "monster/rat/rat", "rat_idle", 5, 0, 12, 8 );
	}

	static EntityDefinition Actor( string name, string title, string model, string preview, float health, float damage,
		float width, float height, string attack = "attack", int hitEvent = 0, bool melee = false ) =>
		new( "vtmb", EntityKind.Npc, name, title, $"models/character/{model}.mdl", preview )
		{
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.Root.Tags.Add( SourceRegionMap.MobileTag );
				var npc = p.Npc<CreatureNpc>();
				npc.Passive = damage == 0;
				npc.HatesCombine = false;
				npc.Health = health;
				npc.EyeHeight = height * 0.85f;
				npc.Attack = attack;
				npc.AttackDamage = damage;
				npc.MeleeHitEvent = hitEvent;
				// Models whose attacks are tagged ACT_MELEE_ATTACK pick among them; the attack label is the fallback.
				if ( melee )
					p.Root.AddComponent<MeleeActivity>();
				p.Navigation( radius: width * 0.5f, height: height );
				p.Box( width, height );
			}
		};

	internal static string PlacedPrefab( string className ) => className switch
	{
		"npc_vpedestrian" or "npc_vdialogpedestrian" => Pedestrian,
		"npc_vzombie" => Zombie,
		"npc_vtzimiscerunner" => Runner,
		"npc_vtzimisce" => Creation,
		"npc_vtzimisceheadclaw" => Headclaw,
		"npc_vdog" => Dog,
		"npc_vrat" or "npc_vscurrying" => Rat,
		"npc_vhumancombatant" or "npc_vhumancombatpatrol" or "npc_vsabbatgunman" or "npc_vcop" => Combatants.Generic,
		_ => null
	};
}

[Title( "Bloodlines NPC Spawn" )]
[Category( "Source 1" )]
public sealed class NpcSpawn : Component
{
	[ConVar( "vtmb_map_npcs", ConVarFlags.Server, Help = "Spawn Bloodlines NPC placements and encounters. Set before entering or restarting a map." )]
	public static bool MapNpcsEnabled { get; set; }

	[Property] public string Prefab { get; set; }
	[Property] public string ModelPath { get; set; }
	[Property] public int Skin { get; set; }
	/// <summary>A weapon prefab to arm a combatant with in place of its default.</summary>
	[Property] public string Weapon { get; set; }
	/// <summary>Leaves the player and other NPCs be unless provoked (player_reaction D_NU or D_LI).</summary>
	[Property] public bool Neutral { get; set; }
	[Property] public bool StartHidden { get; set; }

	bool _spawned;
	bool CanSpawn => MapNpcsEnabled && !Scene.IsEditor && Networking.IsHost && !_spawned;

	protected override void OnStart()
	{
		if ( !StartHidden ) Spawn();
	}

	public void Reveal( float delay )
	{
		if ( !CanSpawn ) return;
		if ( delay > 0 ) _ = RevealAfter( delay );
		else Spawn();
	}

	async Task RevealAfter( float delay )
	{
		await GameTask.DelaySeconds( delay );
		if ( IsValid ) Spawn();
	}

	void Spawn()
	{
		if ( !CanSpawn || GameObject.GetPrefab( Prefab ) is not { } prefab )
			return;
		_spawned = true;
		var npc = prefab.Clone( new CloneConfig { Transform = WorldTransform, StartEnabled = false } );
		var model = npc.GetComponentInChildren<MountedModel>( true );
		model.ModelPath = ModelPath;
		if ( Skin > 0 )
			model.Renderer.MaterialGroup = $"Skin {Skin}";
		npc.SetParent( GameObject, keepWorldPosition: true );
		npc.Name = GameObject.Name;
		npc.Enabled = true;
		if ( npc.GetComponent<CombatNpc>() is { } combatant )
		{
			if ( Neutral )
				combatant.Faction = Factions.Citizen;
			if ( Weapon is { Length: > 0 } && GameObject.GetPrefab( Weapon ) is { } weapon )
				combatant.ArmWith( weapon );
		}
		// Spawned after its weapon, so the weapon goes out in the NPC's spawn snapshot.
		npc.NetworkSpawn();
	}
}
