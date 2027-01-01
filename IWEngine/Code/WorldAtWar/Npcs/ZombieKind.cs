namespace IWEngine.WorldAtWar;

/// <summary>
/// One enemy in the spawn menu. Bodies and heads are the starts of model names, and clips are the starts of animation
/// names; everything found is used, for variety.
/// </summary>
sealed record ZombieKind( string Id, string Title, string Rig, string[] Bodies, string[] Heads )
{
	public string[] Idle { get; init; } = ["ai_zombie_idle_v1_delta"];
	public string[] Gaits { get; init; } = ["ai_zombie_walk_v", "ai_zombie_walk_fast_v", "ai_zombie_run_v", "ai_zombie_sprint_v"];
	public string[] Attacks { get; init; } = ["ai_zombie_attack_v1", "ai_zombie_attack_v4", "ai_zombie_attack_v6"];
	public string[] Deaths { get; init; } = [];
	/// <summary>Getting around with one leg and with none, and what those do.</summary>
	public string[] Crawls { get; init; } = ["ai_zombie_crawl", "ai_zombie_crawl_v1", "ai_zombie_crawl_v2", "ai_zombie_crawl_v3", "ai_zombie_crawl_v4"];
	public string[] HandWalks { get; init; } = ["ai_zombie_walk_on_hands_a", "ai_zombie_walk_on_hands_b"];
	public string[] CrawlAttacks { get; init; } = ["ai_zombie_attack_crawl", "ai_zombie_attack_crawl_lunge"];
	public string[] CrawlTears { get; init; } = [.. BarredWindow.SpotNames.SelectMany( x => Enumerable.Range( 1, 6 ).Select( y => $"ai_zombie_boardtear_crawl_{x}_{y}" ) )];
	/// <summary>Climbing out of the ground, from slow to fast.</summary>
	public string[] Rises { get; init; } = ["ai_zombie_traverse_ground_v1_walk", "ai_zombie_traverse_ground_v2_walk_alta", "ai_zombie_traverse_ground_v1_run", "ai_zombie_traverse_ground_climbout_fast"];
	/// <summary>Climbing over things, and what they do at windows with boards.</summary>
	public string[] Crossings { get; init; } = ["ai_zombie_traverse_v1", "ai_zombie_traverse_v2", "ai_zombie_traverse_v5", "ai_zombie_traverse_v6", "ai_zombie_traverse_v7", "ai_zombie_jump_up_2_climb", "ai_zombie_traverse_crawl_v1", "ai_zombie_crawl_jump_up_2_climb", .. new[] { 72, 97, 127, 184, 189 }.Select( x => $"ai_zombie_crawl_jump_down_{x}" ), .. new[] { 40, 72, 96, 120, 127, 184, 190 }.Select( x => $"ai_zombie_jump_down_{x}" )];
	public string[] Tears { get; init; } = ["ai_zombie_door_tear_high", "ai_zombie_door_tear_low", "ai_zombie_door_tear_left", "ai_zombie_door_tear_right", .. BarredWindow.SpotNames.SelectMany( x => Enumerable.Range( 1, 6 ).Select( y => $"ai_zombie_boardtear_{x}_{y}" ) )];
	public string[] Reaches { get; init; } = ["ai_zombie_window_attack_arm_l_out", "ai_zombie_window_attack_arm_r_out"];
	public string[] Taunts { get; init; } = ["ai_zombie_taunts_1", "ai_zombie_taunts_2", "ai_zombie_taunts_7"];
	public ZombieFall Fall { get; init; } = ZombieFall.Limp;
	public float Health { get; init; } = 150;
	public float Damage { get; init; } = 50;
	public float Range { get; init; } = 60;
	public float Radius { get; init; } = 14;
	public float Height { get; init; } = 68;
	public ZombieVoice Voice { get; init; } = ZombieVoice.Zombie;

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static ZombieKind[] All =>
	[
		new( "nacht", "Nazi Zombie", "zombie", ["char_ger_honorgd_body1_", "char_ger_honorgd_body2_"], ["char_ger_honorgd_zombiehead"] ),
		new( "sumpf", "Imperial Army Zombie", "zombie", ["char_jap_impinf_body5z_"], ["char_jap_impinf2_zombiehead"] )
			{ Gaits = ["ai_zombie_jap_walk_v", "ai_zombie_jap_run_v", "ai_zombie_sprint_v"], Attacks = ["ai_zombie_jap_attack_v"] },
		new( "factory", "Der Riese Zombie", "zombie", ["char_ger_honorgd_bodyz1_", "char_ger_honorgd_bodyz2_"], ["char_ger_honorgd_zombiehead"] ),
		new( "hellhound", "Hellhound", "dog", ["zombie_wolf"], [] )
			{ Idle = ["zombie_dog_idle"], Gaits = ["zombie_dog_run", "zombie_dog_run_2"], Attacks = ["zombie_dog_run_attack"], Deaths = ["zombie_dog_death_front", "zombie_dog_death_hit_"], Crawls = [], HandWalks = [], CrawlAttacks = [], CrawlTears = [], Rises = [], Crossings = ["zombie_dog_run_jump_window_40", "zombie_dog_traverse_up_40", "zombie_dog_traverse_up_80", "zombie_dog_traverse_down_40", "zombie_dog_traverse_down_96", "zombie_dog_traverse_down_126", "zombie_dog_traverse_down_190"], Tears = [], Reaches = [], Taunts = [], Fall = ZombieFall.Vanish,
				Health = 400, Damage = 40, Range = 80, Radius = 14, Height = 40, Voice = ZombieVoice.Hound }
	];
}
