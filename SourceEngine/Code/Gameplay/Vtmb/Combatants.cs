using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Source1.Vtmb;

/// <summary>
/// Bloodlines' armed humans (npc_VHumanCombatant, and the npc_VSabbatGunman and npc_VCop that share its behaviour), with
/// SourceEngine's soldier behaviour and <see cref="HumanAnimator"/> for the game's per-gun activities. The spawn menu's
/// set uses common models and the guns they carry in the game; a map's placements use the generic combatant with the
/// placement's model and gun. They see 1500 units, the vision most authored placements give, and stand 32 x 72 like
/// the game's human hull. Health is approximate: the game rolls it from stat templates in its code.
/// </summary>
[Library]
public static class Combatants
{
	/// <summary>The prefab a map's armed human placements spawn, rearmed with the placement's gun.</summary>
	internal const string Generic = "human_combatant";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return Human( Generic, "Bloodlines Gunman", "npc/common/gangmember_male_2/gangmember_male_2", "item_w_glock_17c", 50 );
		yield return Human( "thug", "Bloodlines Thug", "npc/common/gangmember_male_1/sabbat_gangmember_1_ref", "item_w_thirtyeight", 50 );
		yield return Human( "security_guard", "Security Guard", "npc/common/security_guard/security_guard_skinny/security_guard_skinny", "item_w_thirtyeight", 50 );
		yield return Human( "cop", "Police Officer", "npc/common/cop_variant/regular_cop/regular_cop", "item_w_glock_17c", 60 );
		yield return Human( "swat", "SWAT Officer", "npc/common/super_swat/super_swat", "item_w_steyr_aug", 90 );
		yield return Human( "tong", "Tong Gangster", "npc/unique/chinatown/tong/tong", "item_w_mac_10", 50 );
		yield return Human( "temple_guard", "Kuei-jin Temple Guard", "npc/unique/chinatown/temple_guard/temple_guard", "item_w_mac_10", 70 );
		yield return Human( "vampire_hunter", "Vampire Hunter", "npc/unique/society_of_leopold/average_vampire_hunter/average_vampire_hunter", "item_w_ithaca_m_37", 70 );
		yield return Human( "elite_hunter", "Elite Vampire Hunter", "npc/unique/society_of_leopold/elite_hunter/elite_hunter", "item_w_supershotgun", 100 );
		yield return Human( "sabbat_gunman", "Sabbat Gunman", "npc/common/sabbat_henchman/sabbat_henchman", "item_w_ithaca_m_37", 80 );
	}

	static EntityDefinition Human( string name, string title, string model, string weapon, float health ) =>
		new( "vtmb", EntityKind.Npc, name, title, $"models/character/{model}.mdl", PreviewIdle( weapon ) )
		{
			RequiredPrefabs = [$"entities/weapons/{weapon}.prefab"],
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.Root.Tags.Add( SourceRegionMap.MobileTag );
				p.Root.AddComponent<HumanAnimator>();
				var npc = p.Npc<CombatNpc>();
				npc.Faction = Factions.Enemy;
				npc.Health = health;
				npc.ReloadWhenLow = true;
				p.Root.GetComponent<SensesLayer>( true ).SightRange = 1500;
				p.Navigation( radius: 16, height: 72, opensDoors: true );
				p.Box( 32, 72 );
				// One without its gun (a missing item) still stands and moves.
				if ( p.WeaponChoices( weapon ).Count > 0 )
					npc.Weapon = p.Equip( weapon );
			}
		};

	/// <summary>The held-gun idle the spawn menu previews, from the shared bank's labels.</summary>
	static string PreviewIdle( string weapon ) => weapon switch
	{
		"item_w_glock_17c" => "glock_idle",
		"item_w_thirtyeight" => "smith_idle",
		"item_w_ithaca_m_37" => "m37_idle",
		"item_w_steyr_aug" => "steyr_idle",
		_ => "idle01"
	};

	/// <summary>
	/// The gun a map placement holds: its additionalequipment, else its alternateequipment, when that is a firearm; npc_VCop
	/// carries the Glock its class gives every cop. Null leaves the placement out, since melee weapons aren't covered.
	/// </summary>
	internal static string PlacedWeapon( MapEntity entity, string className )
	{
		foreach ( var key in (ReadOnlySpan<string>)["additionalequipment", "alternateequipment"] )
			if ( entity.Get( key ) is { } item && Firearms.Has( item ) )
				return item.ToLowerInvariant();
		return className == "npc_vcop" ? "item_w_glock_17c" : null;
	}

	/// <summary>player_reaction's relation, such as "D_HT 5": D_HT hates the player; D_NU and D_LI leave them be.</summary>
	internal static bool IsHostile( MapEntity entity ) =>
		entity.Get( "player_reaction" )?.TrimStart().StartsWith( "D_HT", StringComparison.OrdinalIgnoreCase ) == true;
}
