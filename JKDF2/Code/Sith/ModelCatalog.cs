using System;
using Sandbox.Mounting;

namespace SithEngine.Sith;

public readonly record struct ModelCatalogEntry( string VirtualPath, ResourceFlags Flags );

/// <summary>Organizes cryptic JKDF2 8.3 .3DO filenames into browsable Sandbox Mounts folders and readable names.</summary>
public static class ModelCatalog
{
	private static readonly Dictionary<string, (string Path, bool DevOnly)> Explicit = new( StringComparer.OrdinalIgnoreCase )
	{
		// Pickups & Powerups
		["bact"] = ("props/pickups/bacta_tank", false),
		["hepk"] = ("props/pickups/health_pack", false),
		["packrev"] = ("props/pickups/revive_pack", false),
		["shld"] = ("props/pickups/shield_recharge", false),
		["vest"] = ("props/pickups/full_shield_vest", false),
		["vestl"] = ("props/pickups/super_shield_vest", false),
		["battery"] = ("props/pickups/battery", false),
		["ecel"] = ("props/pickups/energy_cell", false),
		["pcel"] = ("props/pickups/power_cell", false),
		["rcrg"] = ("props/pickups/rail_charges", false),
		["boost"] = ("props/pickups/power_boost", false),
		["dark"] = ("props/pickups/mana_boost", false),
		["lite"] = ("props/pickups/light_side_orb", false),
		["mana1"] = ("props/pickups/dark_side_orb", false),
		["gogl"] = ("props/pickups/ir_goggles", false),
		["bpck"] = ("props/pickups/field_backpack", false),
		["stpack"] = ("props/pickups/stormtrooper_backpack", false),
		["disc"] = ("props/pickups/data_disk", false),
		["dkey"] = ("props/pickups/control_room_key", false),
		["b-key"] = ("props/pickups/key_blue", false),
		["g-key"] = ("props/pickups/key_green", false),
		["r-key"] = ("props/pickups/ctf_red_key", false),
		["y-key"] = ("props/pickups/ctf_gold_key", false),
		["keyblu"] = ("props/pickups/blue_wrench_key", false),
		["keyyel"] = ("props/pickups/yellow_wrench_key", false),
		["t-key"] = ("props/pickups/wrench_key", false),
		["flgr"] = ("props/pickups/ctf_red_flag", false),
		["flgy"] = ("props/pickups/ctf_gold_flag", false),
		["bryp"] = ("props/pickups/bryar_pistol_pickup", false),
		["strp"] = ("props/pickups/stormtrooper_rifle_pickup", false),
		["detp"] = ("props/pickups/thermal_detonator_box", false),
		["detp_1"] = ("props/pickups/thermal_detonator_single", false),
		["bowp"] = ("props/pickups/bowcaster_pickup", false),
		["rptp"] = ("props/pickups/imperial_repeater_pickup", false),
		["rldp"] = ("props/pickups/rail_detonator_pickup", false),
		["seqp"] = ("props/pickups/sequencer_box", false),
		["seqp_1"] = ("props/pickups/sequencer_single", false),
		["conp"] = ("props/pickups/concussion_rifle_pickup", false),
		["repp"] = ("props/pickups/repeater_pickup_alt", false),
		["sabp"] = ("props/pickups/lightsaber_pickup", false),
		["ggun"] = ("props/pickups/greedo_blaster_pickup", false),

		// Crates & Containers
		["00crte"] = ("props/crates/crate_generic", false),
		["00crte6x6"] = ("props/crates/crate_6x6", false),
		["00tetris"] = ("props/crates/tetris_crate", false),
		["02crate1"] = ("props/crates/cargo_crate_1", false),
		["02crate2"] = ("props/crates/cargo_crate_2", false),
		["02crate3"] = ("props/crates/cargo_crate_3", false),
		["crt1"] = ("props/crates/crate_1", false),
		["crt2"] = ("props/crates/crate_2", false),
		["crt4-1"] = ("props/crates/imperial_crate_4_1", false),
		["crt4-2"] = ("props/crates/imperial_crate_4_2", false),
		["crt4-3"] = ("props/crates/imperial_crate_4_3", false),
		["crt4-4"] = ("props/crates/imperial_crate_4_4", false),
		["crt4-5"] = ("props/crates/imperial_crate_4_5", false),
		["crt4-6"] = ("props/crates/imperial_crate_4_6", false),
		["crt6-1"] = ("props/crates/imperial_crate_small_explosive", false),
		["crt6-2"] = ("props/crates/imperial_crate_medium_explosive", false),
		["crt_8"] = ("props/crates/imperial_crate_8", false),
		["crttoss1"] = ("props/crates/throw_crate_1", false),
		["crttoss2"] = ("props/crates/throw_crate_2", false),
		["wcrt"] = ("props/crates/wood_crate", false),
		["wcrt2"] = ("props/crates/wood_crate_big", false),
		["wcrt6-0"] = ("props/crates/wood_crate_explosive_1", false),
		["wcrt6-1"] = ("props/crates/wood_crate_explosive_2", false),

		// Characters & Creatures
		["ky"] = ("characters/kyle_katarn", false),
		["st"] = ("characters/stormtrooper", false),
		["s2"] = ("characters/stormtrooper_2", false),
		["s3"] = ("characters/stormtrooper_3", false),
		["s4"] = ("characters/stormtrooper_4", false),
		["io"] = ("characters/imperial_officer", false),
		["ic"] = ("characters/imperial_commando", false),
		["icrpt"] = ("characters/imperial_commando_repeater", false),
		["ja"] = ("characters/jan_ors", false),
		["yu"] = ("characters/dark_jedi_yun", false),
		["yundead"] = ("characters/dark_jedi_yun_injured", false),
		["bo"] = ("characters/dark_jedi_boc", false),
		["ma"] = ("characters/dark_jedi_maw", false),
		["je"] = ("characters/dark_jedi_jerec", false),
		["go"] = ("characters/dark_jedi_gorc", false),
		["pi"] = ("characters/dark_jedi_pic", false),
		["sa"] = ("characters/dark_jedi_sariss", false),
		["8t"] = ("characters/8t88", false),
		["8tsit"] = ("characters/8t88_seated", false),
		["rh"] = ("characters/gran_ree_yees_bounty", false),
		["ry"] = ("characters/gran_ree_yees", false),
		["gm"] = ("characters/gamorrean_guard", false),
		["tk"] = ("characters/tusken_raider", false),
		["th"] = ("characters/tusken_bounty_hunter", false),
		["bs"] = ("characters/trandoshan_bossk", false),
		["bsrld"] = ("characters/trandoshan_railgun", false),
		["gr"] = ("characters/rodian_greedo", false),
		["grgd"] = ("characters/rodian_guard", false),
		["kd"] = ("characters/kell_dragon", false),
		["my"] = ("characters/mynock", false),
		["oc"] = ("characters/octopus", false),
		["su"] = ("characters/dianoga_sucker", false),
		["mn"] = ("characters/civilian_man_1", false),
		["m2"] = ("characters/civilian_man_2", false),
		["wm"] = ("characters/civilian_woman_1", false),
		["w2"] = ("characters/civilian_woman_2", false),
		["ugalt"] = ("characters/civilian_ugnaught_1", false),
		["u2alt"] = ("characters/civilian_ugnaught_2", false),
		["mx"] = ("characters/max_civilian", false),
		["mndr"] = ("characters/mndr_creature", false),
		["aabody"] = ("characters/rebel_body", false),
		["aalegs"] = ("characters/rebel_legs", false),

		// Droids & Probes
		["r2"] = ("props/droids/r2_unit", false),
		["r5"] = ("props/droids/r5_unit", false),
		["c2"] = ("props/droids/c2po_protocol", false),
		["c3"] = ("props/droids/c3po_protocol", false),
		["pd"] = ("props/droids/gonk_power_droid", false),
		["pd45"] = ("props/droids/gonk_power_droid_angled", false),
		["med"] = ("props/droids/medical_droid", false),
		["wg"] = ("props/droids/weegee_droid", false),
		["pb"] = ("props/droids/imperial_probe_droid", false),
		["rs"] = ("props/droids/robot_sentry", false),
		["remo"] = ("props/droids/training_remote", false),

		// Ships, Vehicles & Heavy Tech
		["at"] = ("props/ships/at_st_walker", false),
		["crow"] = ("props/ships/moldy_crow", false),
		["shut"] = ("props/ships/imperial_shuttle", false),
		["ttrn"] = ("props/ships/troop_transport", false),
		["cargo"] = ("props/ships/cargo_ship", false),
		["cargo2"] = ("props/ships/fuel_cargo_ship", false),
		["tieb"] = ("props/ships/tie_bomber", false),
		["tieb_1"] = ("props/ships/tie_bomber_1", false),
		["tieb_2"] = ("props/ships/tie_bomber_2", false),
		["tieb_3"] = ("props/ships/tie_bomber_3", false),
		["tieb_4"] = ("props/ships/tie_bomber_4", false),
		["01func"] = ("props/ships/nar_shaddaa_funicular", false),

		// Furniture, Props & Decor
		["00tabl"] = ("props/furniture/table_00", false),
		["01tabl"] = ("props/furniture/table_cantina", false),
		["table07"] = ("props/furniture/table_07", false),
		["table07a"] = ("props/furniture/table_07a", false),
		["table07b"] = ("props/furniture/table_07b", false),
		["tbl2"] = ("props/furniture/table_round", false),
		["tbl4"] = ("props/furniture/table_large", false),
		["chair07"] = ("props/furniture/chair_07", false),
		["chair2"] = ("props/furniture/chair_2", false),
		["chair2m"] = ("props/furniture/chair_2_modern", false),
		["chair3"] = ("props/furniture/chair_3", false),
		["chair3m"] = ("props/furniture/chair_3_modern", false),
		["chr4"] = ("props/furniture/chair_4", false),
		["bed"] = ("props/furniture/bunk_bed", false),
		["sofa"] = ("props/furniture/cantina_sofa", false),
		["carpet"] = ("props/furniture/carpet_rug", false),
		["game"] = ("props/furniture/holo_game_table", false),
		["vegstand"] = ("props/furniture/market_stand", false),
		["clight"] = ("props/furniture/ceiling_light", false),
		["clight0"] = ("props/furniture/ceiling_light_alt", false),
		["lamp"] = ("props/furniture/lamp_post", false),
		["lamp2"] = ("props/furniture/lamp_desk", false),
		["stlamp"] = ("props/furniture/street_lamp", false),
		["stlamp1"] = ("props/furniture/street_lamp_tall", false),
		["g_lite"] = ("props/furniture/recessed_light_g", false),
		["l_lite"] = ("props/furniture/recessed_light_l", false),
		["lfix"] = ("props/furniture/light_fixture", false),
		["stat"] = ("props/furniture/statue", false),
		["statpole"] = ("props/furniture/statue_pedestal", false),
		["tarp"] = ("props/furniture/tarp_awning", false),
		["cany"] = ("props/furniture/canopy_awning", false),

		// Imperial & Industrial Equipment
		["tur1"] = ("props/imperial/box_turret", false),
		["tur2"] = ("props/imperial/round_turret", false),
		["tur4"] = ("props/imperial/box_turret_quad", false),
		["vap1"] = ("props/imperial/moisture_vaporator", false),
		["wpmp"] = ("props/imperial/water_pump", false),
		["wpmpbloc"] = ("props/imperial/water_pump_block", false),
		["clmp"] = ("props/imperial/docking_clamp", false),
		["cran"] = ("props/imperial/cargo_crane", false),
		["cran45_1"] = ("props/imperial/cargo_crane_angled", false),
		["drill"] = ("props/imperial/mining_drill", false),
		["m2heat"] = ("props/imperial/heater_unit", false),
		["xtank1a"] = ("props/imperial/storage_tank_1a", false),
		["xtank1b"] = ("props/imperial/storage_tank_1b", false),
		["xtank3a"] = ("props/imperial/storage_tank_3a", false),
		["xtank3b"] = ("props/imperial/storage_tank_3b", false),
		["xtank4a"] = ("props/imperial/storage_tank_4a", false),
		["xtank4b"] = ("props/imperial/storage_tank_4b", false),
		["fan0"] = ("props/imperial/fan_small", false),
		["fan0big"] = ("props/imperial/fan_large", false),
		["fan1"] = ("props/imperial/ceiling_fan", false),

		// Weapons (world / projectile / pickup gear)
		["fistg"] = ("weapons/fists_hands", false),
		["bry0"] = ("weapons/bryar_bolt_0", false),
		["bry1"] = ("weapons/bryar_bolt_1", false),
		["bryg"] = ("weapons/bryar_pistol_world", false),
		["str0"] = ("weapons/stormtrooper_bolt", false),
		["strg"] = ("weapons/stormtrooper_rifle_world", false),
		["det0"] = ("weapons/thermal_detonator_thrown", false),
		["detg"] = ("weapons/thermal_detonator_world", false),
		["bow0"] = ("weapons/bowcaster_bolt_0", false),
		["bow1"] = ("weapons/bowcaster_bolt_1", false),
		["bowg"] = ("weapons/bowcaster_world", false),
		["rpt0"] = ("weapons/repeater_bolt", false),
		["rptg"] = ("weapons/repeater_world", false),
		["rep0"] = ("weapons/repeater_alt_bolt", false),
		["rld0"] = ("weapons/rail_detonator_rocket", false),
		["rldg"] = ("weapons/rail_detonator_world", false),
		["seq0"] = ("weapons/sequencer_charge_armed", false),
		["seqg"] = ("weapons/sequencer_charge_world", false),
		["con0"] = ("weapons/concussion_blast_0", false),
		["con1"] = ("weapons/concussion_blast_1", false),
		["con2"] = ("weapons/concussion_blast_2", false),
		["con5"] = ("weapons/concussion_blast_5", false),
		["cong"] = ("weapons/concussion_rifle_world", false),
		["sab0"] = ("weapons/lightsaber_thrown", false),
		["sabg"] = ("weapons/lightsaber_world", false),
		["pist"] = ("weapons/pistol_generic", false),

		// Hidden internal/FX/viewmodel meshes (kept loaded by path lookup, hidden from spawn UI)
		["dflt"] = ("internal/default_placeholder", true),
		["ligt"] = ("internal/force_lightning_1", true),
		["ligt2"] = ("internal/force_lightning_2", true),
		["sphere"] = ("internal/force_shield_sphere", true),
		["sphere2"] = ("internal/force_shield_sphere_2", true),
		["shard0"] = ("internal/glass_shard", true),
	};

	public static ModelCatalogEntry Resolve( string modelFileName )
	{
		var stem = Path.GetFileNameWithoutExtension( modelFileName ).ToLowerInvariant();

		if ( Explicit.TryGetValue( stem, out var mapped ) )
			return new ModelCatalogEntry( mapped.Path, mapped.DevOnly ? ResourceFlags.DeveloperOnly : default );

		// Viewmodels (*v.3do) — internal only for Phase 2 weapons.
		if ( IsViewmodelStem( stem ) )
			return new ModelCatalogEntry( $"internal/viewmodels/{stem}", ResourceFlags.DeveloperOnly );

		// Debris & tiny fragments.
		if ( stem.StartsWith( "v_deb", StringComparison.Ordinal ) || stem.StartsWith( "shrp_", StringComparison.Ordinal ) )
			return new ModelCatalogEntry( $"internal/debris/{stem}", ResourceFlags.DeveloperOnly );

		// Character skin variations (kya10..kyy0) & gibs/limbs.
		if ( stem.StartsWith( "ky", StringComparison.Ordinal ) && stem.Length > 2 )
			return new ModelCatalogEntry( $"characters/kyle_variants/{stem}", default );

		if ( stem.EndsWith( "limb", StringComparison.Ordinal ) ||
			stem.EndsWith( "eaten", StringComparison.Ordinal ) ||
			stem.EndsWith( "head", StringComparison.Ordinal ) ||
			stem.EndsWith( "str", StringComparison.Ordinal ) ||
			stem.EndsWith( "out", StringComparison.Ordinal ) ||
			stem.StartsWith( "stgib", StringComparison.Ordinal ) ||
			stem == "stlt" ||
			stem == "19hands" ||
			stem == "21hands" )
		{
			return new ModelCatalogEntry( $"characters/parts/{stem}", default );
		}

		if ( stem.StartsWith( "c2", StringComparison.Ordinal ) ||
			stem.StartsWith( "c3", StringComparison.Ordinal ) )
		{
			// Note: c2x6, c3x8 etc. are catwalks; c2limb/c3limb are droid parts.
			if ( !stem.Contains( 'x', StringComparison.Ordinal ) )
				return new ModelCatalogEntry( $"characters/parts/{stem}", default );
		}

		if ( stem.StartsWith( "pb_", StringComparison.Ordinal ) )
			return new ModelCatalogEntry( $"props/droids/{stem}", default );

		if ( stem.StartsWith( "bottle", StringComparison.Ordinal ) )
			return new ModelCatalogEntry( $"props/furniture/{stem}", default );

		if ( stem.StartsWith( "bust", StringComparison.Ordinal ) )
			return new ModelCatalogEntry( $"props/furniture/{stem}", default );

		if ( stem.StartsWith( "01rfd", StringComparison.Ordinal ) ||
			stem.StartsWith( "06lock", StringComparison.Ordinal ) ||
			stem.StartsWith( "06count", StringComparison.Ordinal ) ||
			stem.StartsWith( "cab_", StringComparison.Ordinal ) ||
			stem.StartsWith( "payload", StringComparison.Ordinal ) ||
			stem is "06bolt" or "09bogus" or "09doct1" or "09tnk" or "09slice" or "wght01" )
		{
			return new ModelCatalogEntry( $"props/imperial/{stem}", default );
		}

		if ( IsArchitectureStem( stem ) )
			return new ModelCatalogEntry( $"architecture/{stem}", default );

		return new ModelCatalogEntry( $"props/misc/{stem}", default );
	}

	private static bool IsViewmodelStem( string stem )
	{
		return stem is "fistv" or "bryv" or "strv" or "detv" or "bowv" or "rptv" or "repv" or "rldv" or "seqv" or "conv" or "sabv";
	}

	private static bool IsArchitectureStem( string stem )
	{
		return stem.Contains( "door", StringComparison.Ordinal ) ||
			stem.Contains( "elev", StringComparison.Ordinal ) ||
			stem.Contains( "colm", StringComparison.Ordinal ) ||
			stem.Contains( "beam", StringComparison.Ordinal ) ||
			stem.Contains( "pip", StringComparison.Ordinal ) ||
			stem.Contains( "brdg", StringComparison.Ordinal ) ||
			stem.Contains( "uwalk", StringComparison.Ordinal ) ||
			stem.Contains( "wlkr", StringComparison.Ordinal ) ||
			stem.Contains( "wlk", StringComparison.Ordinal ) ||
			stem.Contains( "pad", StringComparison.Ordinal ) ||
			stem.Contains( "slab", StringComparison.Ordinal ) ||
			stem.Contains( "block", StringComparison.Ordinal ) ||
			stem.Contains( "bayd", StringComparison.Ordinal ) ||
			stem.Contains( "water", StringComparison.Ordinal ) ||
			stem.Contains( "grnd", StringComparison.Ordinal ) ||
			stem.Contains( "rck", StringComparison.Ordinal ) ||
			stem.Contains( "step", StringComparison.Ordinal ) ||
			stem.Contains( "lift", StringComparison.Ordinal ) ||
			stem.Contains( "wedge", StringComparison.Ordinal ) ||
			stem.StartsWith( "d2x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d3x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d4x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d5x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d6x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d8x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d9x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d10x", StringComparison.Ordinal ) ||
			stem.StartsWith( "d11x", StringComparison.Ordinal ) ||
			stem.StartsWith( "e2x", StringComparison.Ordinal ) ||
			stem.StartsWith( "e3x", StringComparison.Ordinal ) ||
			stem.StartsWith( "e4x", StringComparison.Ordinal ) ||
			stem.StartsWith( "e6x", StringComparison.Ordinal ) ||
			stem.StartsWith( "e8x", StringComparison.Ordinal ) ||
			stem.StartsWith( "c2x", StringComparison.Ordinal ) ||
			stem.StartsWith( "c3x", StringComparison.Ordinal ) ||
			stem.StartsWith( "l4x", StringComparison.Ordinal ) ||
			stem.StartsWith( "ld4x", StringComparison.Ordinal ) ||
			stem.StartsWith( "01c", StringComparison.Ordinal ) ||
			stem.StartsWith( "03d", StringComparison.Ordinal ) ||
			stem.StartsWith( "04p", StringComparison.Ordinal ) ||
			stem.StartsWith( "06d", StringComparison.Ordinal ) ||
			stem.StartsWith( "07d", StringComparison.Ordinal ) ||
			stem.StartsWith( "08d", StringComparison.Ordinal ) ||
			stem.StartsWith( "09d", StringComparison.Ordinal ) ||
			stem.StartsWith( "10d", StringComparison.Ordinal ) ||
			stem.StartsWith( "12d", StringComparison.Ordinal ) ||
			stem.StartsWith( "14d", StringComparison.Ordinal ) ||
			stem.StartsWith( "15c", StringComparison.Ordinal ) ||
			stem.StartsWith( "15r", StringComparison.Ordinal ) ||
			stem.StartsWith( "19e", StringComparison.Ordinal ) ||
			stem.StartsWith( "dr", StringComparison.Ordinal ) ||
			stem is "01frt" or "01colm" or "8x8ev" or "boom" or "ctf_e3x3" or "j2x3" or "jmnd" or "plathalf" or "pontoon" or "r2x1" or "rok_2" or "rope03" or "trid" or "trel" or "walt_a" or "walt_b" or "wn3a" or "wn3b" or "m10colmn";
	}
}
