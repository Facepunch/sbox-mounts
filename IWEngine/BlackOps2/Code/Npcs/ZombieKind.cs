namespace BlackOps2;

/// <summary>
/// One enemy in the spawn menu. Bodies and heads are the starts of model names, and clips are the starts of
/// animation names; everything found is used, for variety.
/// </summary>
sealed record ZombieKind( string Id, string Title, string Rig, string[] Bodies, string[] Heads )
{
	public string Prefix { get; init; } = "ai_zombie_";
	public string[] Idle { get; init; } = ["idle_v1"];
	public string[] Gaits { get; init; } = ["walk_fast_v", "run_v", "sprint_v1", "sprint_v2"];
	public string[] Attacks { get; init; } = ["attack_v1", "attack_v4", "attack_v6"];
	public string[] Deaths { get; init; } = ["firestaff_death_collapse_"];
	/// <summary>For those who have lost their legs.</summary>
	public string[] Crawls => Rig == "zombie" ? ["crawl_v", "crawl_sprint"] : [];
	public string[] CrawlAttacks => Rig == "zombie" ? ["attack_crawl", "attack_crawl_lunge"] : [];
	public string[] CrawlDeaths => Rig == "zombie" ? ["crawl_death"] : [];
	/// <summary>Climbing out of the ground, from slow to fast. In Origins they are dug up already.</summary>
	public string[] Rises => Rig != "zombie" ? [] : Id.StartsWith( "origins" ) ? ["traverse_ground_dugup"] : ["traverse_ground_v1_walk", "traverse_ground_v2_walk_alta", "traverse_ground_v1_run", "traverse_ground_climbout_fast"];
	public string[] BuriedDeaths => Rig == "zombie" ? ["traverse_ground_v1_deathinside", "traverse_ground_v1_deathinside_alt"] : [];
	public string[] RisingDeaths => Rig == "zombie" ? ["traverse_ground_v1_deathoutside", "traverse_ground_v1_deathoutside_alt"] : [];
	/// <summary>How they take special weapons: shock, ice, fire, acid and goo.</summary>
	public string[] Reactions => Rig != "zombie" ? [] : ["dlc4_tesla_death_", "dlc4_tesla_crawl_death_", "dlc4_freeze_death_", "dlc4_crawl_freeze_death_", "firestaff_death_walking_", "acid_stun_", "walk_slipslide", "run_slipslide"];
	/// <summary>Tearing boards off windows, reaching through them and climbing in.</summary>
	public string[] Tears => Rig == "zombie" ? ["boardtear_aligned_", "crawl_boardtear_aligned_m_"] : [];
	public string[] Reaches => Rig == "zombie" ? ["window_attack_arm_"] : [];
	public string[] Climbs => Rig == "zombie" ? ["barricade_enter_m_v1", "barricade_enter_m_v2", "barricade_enter_m_v5", "barricade_enter_m_v6", "barricade_enter_m_v7", "barricade_enter_l", "barricade_enter_r", "barricade_enter_run_", "barricade_enter_sprint_", "crawl_barricade_enter_"] : [];
	/// <summary>Jumping, climbing and dropping wherever the maps have them do that.</summary>
	public string[] Crossings => Rig == "zombie" ? ["traverse_v", "traverse_crawl_v", "jump_down_", "jump_up_", "jump_across_", "crawl_jump_", "traverse_48", "crawl_traverse_48", "traverse_alcove_", "traverse_scaffold_", "traverse_dierise_", "crawl_traverse_dierise_", "traverse_diner_", "crawl_traverse_diner_", "traverse_lower_", "vaultover_", "crawl_vaultover_", "climb_over_", "crawl_climb_over_", "climb_up_ext_"] : [];
	/// <summary>The light in their eyes. Only common zombies have it, in the colour of their map.</summary>
	public string Eyes => !Ordinary ? null : Id switch { "prison" => "maps/zombie_alcatraz/fx_zombie_eye_single_red", "origins_crusader" => "maps/zombie/fx_zombie_crusader_eyes", _ => "misc/fx_zombie_eye_single" };
	/// <summary>Ordinary zombies drop where they are shot. The others have a death of their own.</summary>
	public ZombieFall Fall { get; init; } = ZombieFall.Limp;
	public float Health { get; init; } = 150;
	/// <summary>Ordinary enemies get stronger every round instead of having a health of their own.</summary>
	public bool Ordinary => Health == 150;
	public float Damage { get; init; } = 50;
	public float Range { get; init; } = 60;
	public float Radius { get; init; } = 14;
	public float Height { get; init; } = 68;
	public ZombieVoice Voice { get; init; } = ZombieVoice.Zombie;

	public bool Uses( string animation ) => Idle.Concat( Gaits ).Concat( Attacks ).Concat( Deaths ).Concat( Crawls ).Concat( CrawlAttacks ).Concat( CrawlDeaths ).Concat( Rises ).Concat( BuriedDeaths ).Concat( RisingDeaths ).Concat( Reactions ).Concat( Tears ).Concat( Reaches ).Concat( Climbs ).Concat( Crossings )
		.Any( x => animation.StartsWith( Prefix + x, StringComparison.OrdinalIgnoreCase ) );

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static ZombieKind[] All =>
	[
		new( "transit", "TranZit Zombie", "zombie", ["c_zom_zombie1_body", "c_zom_zombie2_body", "c_zom_zombie3_body"], ["c_zom_zombie_head_a", "c_zom_zombie_head_k", "c_zom_zombie_head_l", "c_zom_zombie_head_n"] ),
		new( "nuketown", "Nuketown Zombie", "zombie", ["c_zom_dlc0_zom_sol_body", "c_zom_dlc0_zom_solciv_body"], ["c_zom_dlc0_zom_head"] ),
		new( "nuketown_hazmat", "Hazmat Zombie", "zombie", ["c_zom_dlc0_zom_haz_body"], ["c_zom_dlc0_zom_haz_head_mask"] ),
		new( "dierise", "Die Rise Zombie", "zombie", ["c_zom_zombie_civ_shorts_body", "c_zom_zombie_scientist_body", "c_zom_zombie_soldier_body"], ["c_zom_zombie_chinese_head"] ),
		new( "prison", "Mob of the Dead Zombie", "zombie", ["c_zom_guard_body", "c_zom_inmate_body"], ["c_zom_zombie_hellcatraz_head", "c_zom_zombie_slackjaw_head", "c_zom_zombie_barbwire_head"] ),
		new( "buried", "Buried Zombie", "zombie", ["c_zom_zombie_buried_civilian_body", "c_zom_zombie_buried_miner_body"], ["c_zom_zombie_buried_male_head"] ),
		new( "buried_saloon", "Saloon Girl Zombie", "zombie", ["c_zom_zombie_buried_sgirl_body"], ["c_zom_zombie_buried_sgirl_head"] ),
		new( "origins", "Origins Zombie", "zombie", ["c_zom_tomb_german_body_"], ["c_zom_tomb_german_head"] ),
		new( "origins_crusader", "Crusader Zombie", "zombie", ["c_zom_tomb_crusader_body_1", "c_zom_tomb_crusader_body_2"], ["c_zom_tomb_crusader_head1", "c_zom_tomb_crusader_head2"] ),
		new( "leaper", "Jumping Jack", "leaper", ["c_zom_leaper_body"], ["c_zom_leaper_head"] )
			{ Idle = ["quad_idle"], Gaits = ["leaper_run_"], Attacks = ["leaper_attack_"], Deaths = ["leaper_death_"], Fall = ZombieFall.Animated, Damage = 25, Range = 80, Height = 44,
				Voice = new() { Ambient = "zmb_vocals_leaper_ambience", Chase = "zmb_vocals_leaper_ambience", Attack = "zmb_vocals_leaper_attack", Death = "zmb_vocals_leaper_death", Spawn = "zmb_vocals_leaper_spawn" } },
		new( "brutus", "Brutus", "cellbreaker", ["c_zom_cellbreaker_fb"], [] )
			{ Idle = ["cellbreaker_idle_a"], Gaits = ["cellbreaker_run_"], Attacks = ["cellbreaker_attack_swing"], Deaths = ["cellbreaker_death_a"], Fall = ZombieFall.Animated, Health = 2000, Damage = 60, Range = 75, Radius = 18, Height = 80,
				Voice = new() { Ambient = "vox_brutus_brutus_arrives_*", Chase = "vox_brutus_brutus_arrives_*", Death = "zmb_ai_brutus_death", Spawn = "zmb_ai_brutus_spawn", Step = "fly_step_brutus" } },
		new( "panzer", "Panzer Soldat", "mech", ["c_zom_mech_body"], [] )
			{ Idle = ["mech_idle"], Gaits = ["mech_run"], Attacks = ["mech_melee_"], Deaths = ["mech_death"], Fall = ZombieFall.Animated, Health = 3000, Damage = 75, Range = 85, Radius = 24, Height = 92,
				Voice = new() { Ambient = "zmb_ai_mechz_vox_ambient", Chase = "zmb_ai_mechz_vox_ambient", Attack = "zmb_ai_mechz_vox_swing", Pain = "zmb_ai_mechz_vox_pain", Death = "zmb_ai_mechz_vox_death", Spawn = "zmb_ai_mechz_vox_angry", Step = "fly_step_mechz" } },
		new( "avogadro", "Avogadro", "avogadro", ["c_zom_avagadro_fb"], [] )
			{ Idle = ["avogadro_idle_v1"], Gaits = ["avogadro_run_v1", "avogadro_sprint_v1"], Attacks = ["avogadro_melee_attack_"], Deaths = ["avogadro_exit"], Fall = ZombieFall.Vanish, Health = 1000, Damage = 50, Range = 75,
				Voice = new() { Attack = "zmb_avogadro_attack", Pain = "zmb_avogadro_pain", Death = "zmb_avogadro_death", Spawn = "zmb_avogadro_spawn_3d", Hum = "zmb_avogadro_loop" } },
		new( "leroy", "Leroy", "sloth", ["c_zom_buried_sloth_fb"], [] )
			{ Idle = ["sloth_idle"], Gaits = ["sloth_run"], Attacks = ["sloth_attack_v"], Deaths = ["sloth_death"], Fall = ZombieFall.Animated, Health = 2500, Damage = 50, Range = 95, Radius = 24, Height = 100,
				Voice = new() { Ambient = "zmb_ai_sloth_vox_exert", Chase = "zmb_ai_sloth_vox_roar", Attack = "zmb_ai_sloth_vox_swing", Pain = "zmb_ai_sloth_vox_pain", Death = "zmb_ai_sloth_vox_fall", Spawn = "zmb_ai_sloth_vox_roar", Hum = "zmb_ai_sloth_lp_breathe", Step = "fly_step_sloth_run_default" } }
	];
}
