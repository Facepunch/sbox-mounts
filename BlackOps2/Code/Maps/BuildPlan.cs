namespace BlackOps2;

/// <summary>Something that players carry around, and can put down or hold in front of them.</summary>
public enum Device { None, Shield, Turbine, Turret, Trap, Springpad, Subwoofer, Chopper, Drone }

/// <summary>A piece of something that players can build.</summary>
/// <param name="Socket">The bone of the finished model that it hangs on.</param>
/// <param name="Icon">The game's picture of it, or null for its pieces that everyone shares.</param>
/// <param name="Spots">Where it can lie when a game starts.</param>
/// <param name="Built">Where it goes, if it isn't a part of a finished model.</param>
sealed record BuildPart( string Id, string Model, string Socket, string Icon, Transform[] Spots, Transform? Built )
{
	/// <summary>It turns when someone uses what it's a part of, which shows it from then on.</summary>
	public bool Moves => Built is not null && !Model.EndsWith( "_body" );
}

/// <summary>A table to build things on.</summary>
sealed record BenchPlan( string Id, Transform At, Vector3 Counter );

/// <summary>Something that players can build from its parts, at one of some places.</summary>
/// <param name="Model">What it looks like when it's done, or null when only its parts are there.</param>
sealed record BuildPlan( string Id, string Title, string Model, BuildPart[] Parts, BenchPlan[] Benches )
{
	/// <summary>What whoever comes to the bench gets, once it's done.</summary>
	public string Gun { get; init; }
	public Device Device { get; init; }
	/// <summary>A machine that is there once it's done, and where.</summary>
	public (string Id, Transform At)? Machine { get; init; }
	/// <summary>Everyone has all the parts that anyone finds.</summary>
	public bool IsShared { get; init; }

	/// <summary>What they do at the bench.</summary>
	public string Work => Id == BuildKind.Fuel ? "refuel the plane" : $"build the {Title}";

	public string KeyOf( BuildPart part ) => $"{Id}/{part.Id}";
}

/// <summary>What the game lets players build, by the names in its maps.</summary>
/// <param name="Trigger">The place to build it. Those that can be built at any table have none.</param>
/// <param name="Parts">The names of the places of each part, its model if those don't say, where it goes and its picture.</param>
sealed record BuildKind( string Id, string Title, string Trigger, string Model, (string Name, string Model, string Socket, string Icon)[] Parts )
{
	public string Gun { get; init; }
	public Device Device { get; init; }
	public string Machine { get; init; }
	public bool IsShared { get; init; }

	/// <summary>The trigger that belongs to all the tables where anything can be built.</summary>
	public const string AnyBench = "open_craftable_trigger";
	public const string Kit = "packasplat", PowerSwitch = "powerswitch", Plane = "plane", Fuel = "fuel", FuelName = "refuelable_plane_fuel", FuelModel = "accessories_gas_canister_1";
	/// <summary>Bones with what only shows while the plane isn't done.</summary>
	public static string[] PlaneScraps => ["tag_clothes_ground", "tag_engine_ground", "tag_engines_down", "tag_wing_skins_down", "tag_wings_down"];

	static (string, string, string, string) Part( string build, string model, string socket, string icon ) => ($"{build}_{model}", model, socket, icon);

	public static BuildKind[] All =>
	[
		new( "turbine", "Turbine", "turbine_buildable_trigger", "p6_anim_zm_buildable_turbine",
		[
			Part( "turbine", "p6_zm_buildable_turbine_fan", "tag_part_03", "zm_hud_icon_fan" ),
			Part( "turbine", "p6_zm_buildable_turbine_rudder", "tag_part_04", "zm_hud_icon_rudder" ),
			Part( "turbine", "p6_zm_buildable_turbine_mannequin", "tag_part_01", "zm_hud_icon_mannequin" )
		] ) { Device = Device.Turbine },
		new( "turret", "Turret", "turret_buildable_trigger", "p6_anim_zm_buildable_turret",
		[
			Part( "turret", "t6_wpn_lmg_rpd_world", "tag_aim", "zm_hud_icon_turrethead" ),
			Part( "turret", "p6_zm_buildable_turret_mower", "tag_part_01", "zm_hud_icon_lawnmower" ),
			Part( "turret", "p6_zm_buildable_turret_ammo", "tag_part_02", "zm_hud_icon_ammobox" )
		] ) { Device = Device.Turret },
		new( "electric_trap", "Electric Trap", "electric_trap_buildable_trigger", "p6_anim_zm_buildable_etrap",
		[
			Part( "electric_trap", "p6_zm_buildable_etrap_base", "tag_part_02", "zm_hud_icon_coil" ),
			Part( "electric_trap", "p6_zm_buildable_etrap_tvtube", "tag_part_01", "zm_hud_icon_tvtube" ),
			Part( "pap", "p6_zm_buildable_battery", "tag_part_03", "zm_hud_icon_battery" )
		] ) { Device = Device.Trap },
		new( "riotshield", "Zombie Shield", "riotshield_zm_buildable_trigger", "t6_wpn_zmb_shield_world",
		[
			Part( "riotshield_zm", "t6_wpn_zmb_shield_dolly", "tag_riot_shield_dolly", "zm_hud_icon_dolly" ),
			Part( "riotshield_zm", "t6_wpn_zmb_shield_door", "tag_riot_shield_door", "zm_hud_icon_cardoor" )
		] ) { Device = Device.Shield },
		new( "jetgun", "Jet Gun", "jetgun_zm_buildable_trigger", "t6_wpn_zmb_jet_gun_world",
		[
			Part( "jetgun_zm", "p6_zm_buildable_jetgun_wires", "tag_wires", "zm_hud_icon_jetgun_wires" ),
			Part( "jetgun_zm", "p6_zm_buildable_jetgun_engine", "tag_engine", "zm_hud_icon_jetgun_engine" ),
			Part( "jetgun_zm", "p6_zm_buildable_jetgun_guages", "tag_dials", "zm_hud_icon_jetgun_gauges" ),
			Part( "jetgun_zm", "p6_zm_buildable_jetgun_handles", "tag_handles", "zm_hud_icon_jetgun_handles" )
		] ) { Gun = "jetgun_zm" },
		new( PowerSwitch, "Power Switch", "powerswitch_buildable_trigger", null,
		[
			Part( PowerSwitch, "p6_zm_buildable_pswitch_hand", null, "zm_hud_icon_arm" ),
			Part( PowerSwitch, "p6_zm_buildable_pswitch_body", null, "zm_hud_icon_panel" ),
			Part( PowerSwitch, "p6_zm_buildable_pswitch_lever", null, "zm_hud_icon_lever" )
		] ),
		new( "pap", "Pack-a-Punch", "pap_buildable_trigger", "p6_anim_zm_buildable_pap",
		[
			Part( "pap", "p6_zm_buildable_battery", "tag_part_03", "zm_hud_icon_battery" ),
			Part( "pap", "p6_zm_buildable_pap_body", "tag_part_02", "zm_hud_icon_papbody" ),
			Part( "pap", "p6_zm_buildable_pap_table", "tag_part_01", "zm_hud_icon_chairleg" )
		] ) { Machine = "pack_a_punch" },
		new( "springpad", "Trample Steam", "springpad_zm_buildable_trigger", "p6_anim_zm_buildable_view_tramplesteam",
		[
			Part( "springpad_zm", "p6_zm_buildable_tramplesteam_door", "tag_part_02", "zom_hud_trample_steam_screen" ),
			Part( "springpad_zm", "p6_zm_buildable_tramplesteam_bellows", "tag_part_04", "zom_hud_trample_steam_bellow" ),
			Part( "springpad_zm", "p6_zm_buildable_tramplesteam_compressor", "tag_part_01", "zom_hud_trample_steam_compressor" ),
			Part( "springpad_zm", "p6_zm_buildable_tramplesteam_flag", "tag_part_03", "zom_hud_trample_steam_whistle" )
		] ) { Device = Device.Springpad },
		new( "slipgun", "Sliquifier", "slipgun_zm_buildable_trigger", "t6_wpn_zmb_slipgun_world",
		[
			Part( "slipgun_zm", "t6_zmb_buildable_slipgun_extinguisher", "tag_co2", "zom_hud_icon_buildable_slip_ext" ),
			Part( "slipgun_zm", "t6_zmb_buildable_slipgun_cooker", "tag_cooker", "zom_hud_icon_buildable_slip_cooker" ),
			Part( "slipgun_zm", "t6_zmb_buildable_slipgun_foot", "tag_foot", "zom_hud_icon_buildable_slip_foot" ),
			Part( "slipgun_zm", "t6_zmb_buildable_slipgun_throttle", "tag_throttle", "zom_hud_icon_buildable_slip_handle" )
		] ) { Gun = "slipgun_zm" },
		new( "subwoofer", "Subsurface Resonator", "subwoofer_zm_buildable_trigger", "t6_wpn_zmb_subwoofer",
		[
			Part( "subwoofer_zm", "t6_wpn_zmb_subwoofer_parts_speaker", "tag_speaker", "zom_hud_icon_buildable_woof_speaker" ),
			Part( "subwoofer_zm", "t6_wpn_zmb_subwoofer_parts_motor", "tag_engine", "zom_hud_icon_buildable_woof_motor" ),
			Part( "subwoofer_zm", "t6_wpn_zmb_subwoofer_parts_table", "tag_spin", "zom_hud_icon_buildable_woof_frame" ),
			Part( "subwoofer_zm", "t6_wpn_zmb_subwoofer_parts_mount", "tag_mount", "zom_hud_icon_buildable_woof_chains" )
		] ) { Device = Device.Subwoofer },
		new( "headchopper", "Head Chopper", "headchopper_buildable_trigger", "t6_wpn_zmb_chopper",
		[
			Part( "headchopper_zm", "t6_wpn_zmb_chopper_part_blade", "tag_saw", "zom_hud_icon_buildable_chop_a" ),
			Part( "headchopper_zm", "t6_wpn_zmb_chopper_part_crank", "tag_crank", "zom_hud_icon_buildable_chop_b" ),
			Part( "headchopper_zm", "t6_wpn_zmb_chopper_part_hinge", "tag_gears", "zom_hud_icon_buildable_chop_c" ),
			Part( "headchopper_zm", "t6_wpn_zmb_chopper_part_mount", "tag_mount", "zom_hud_icon_buildable_chop_d" )
		] ) { Device = Device.Chopper },
		new( "alcatraz_shield", "Zombie Shield", null, "t6_wpn_zmb_shield_dlc2_dmg0_world",
		[
			("alcatraz_shield_zm_dolly", null, "tag_riot_shield_dolly", null), ("alcatraz_shield_zm_door", null, "tag_riot_shield_door", null), ("alcatraz_shield_zm_clamp", null, "tag_riot_shield_wire", null)
		] ) { Device = Device.Shield, IsShared = true },
		new( Kit, "Acid Gat Kit", null, "p6_anim_zm_al_packasplat",
		[
			("packasplat_case", null, "tag_part_01", null), ("packasplat_fuse", null, "tag_part_02", null), ("packasplat_blood", null, "tag_part_03", null)
		] ) { IsShared = true },
		new( Plane, "Plane", "plane_craftable_trigger", "veh_t6_dlc_zombie_plane_whole",
		[
			("plane_cloth", null, "tag_wing_skins_up", "zom_hud_craftable_plane_cloth"), ("plane_engine", null, "tag_engines_up", "zom_hud_craftable_plane_engines"), ("plane_fueltanks", null, "tag_feul_tanks", "zom_hud_craftable_plane_tanks"),
			("plane_rigging", null, "tag_support_upper", "zom_hud_craftable_plane_rigging"), ("plane_steering", null, "tag_control_mechanism", "zom_hud_craftable_plane_valve")
		] ) { IsShared = true },
		new( "tomb_shield", "Zombie Shield", null, "t6_wpn_zmb_shield_dlc4_dmg0_world",
		[
			("tomb_shield_zm_top", null, "tag_riot_shield_top", null), ("tomb_shield_zm_door", null, "tag_riot_shield_door", null), ("tomb_shield_zm_bracket", null, "tag_riot_shield_bracket", null)
		] ) { Device = Device.Shield, IsShared = true },
		new( "drone", "Maxis Drone", null, "veh_t6_dlc_zm_quadrotor",
		[
			("equip_dieseldrone_zm_brain", null, "tag_brain", null), ("equip_dieseldrone_zm_body", null, "tag_body", null), ("equip_dieseldrone_zm_engine", null, "tag_rotor_arms", null)
		] ) { Device = Device.Drone, IsShared = true }
	];
}
