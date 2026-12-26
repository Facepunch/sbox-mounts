namespace BlackOps2;

/// <summary>Something that sells: a perk, a stronger gun or a random one.</summary>
/// <param name="Models">The game's names for it, best first.</param>
sealed record MachineKind( string Id, string Title, string Offer, int Cost, string[] Models, string Sting )
{
	public Perk Perk { get; init; }
	/// <summary>Sells upgrades for the gun in your hands.</summary>
	public bool Upgrades { get; init; }
	/// <summary>Sells a gun, without saying which. See <see cref="MysteryBox"/>.</summary>
	public bool Surprises { get; init; }
	/// <summary>The game's name for the gun it sells, or for ammo once someone has that.</summary>
	public string Gun { get; init; }
	public Blade Blade { get; init; }
	public Throwable? Grenade { get; init; }
	/// <summary>The game's name for what hangs there.</summary>
	public string Ware => Gun ?? (Grenade is { } what ? Throwables.NameOf( what ) : Blade == Blade.Knife ? null : ZombiesMode.NameOf( Blade ));
	/// <summary>It hangs on a wall.</summary>
	public bool Hangs => Gun is not null || Grenade is not null || Blade != Blade.Knife;
	/// <summary>Zombies Mode puts one of these near the players by itself.</summary>
	public bool IsUsual { get; init; } = true;

	// Made anew each time, as s&box keeps static values when code changes while it runs
	public static MachineKind[] All =>
	[
		new( "juggernog", "Juggernog", "Take five hits instead of two", 2500, ["zombie_vending_jugg_on", "p6_zm_al_vending_jugg_on"], "mus_perks_jugganog_sting" ) { Perk = Perk.Juggernog },
		new( "double_tap", "Double Tap II", "Shoot faster, with two bullets for one", 2000, ["zombie_vending_doubletap2_on", "p6_zm_al_vending_doubletap2_on"], "mus_perks_doubletap_sting" ) { Perk = Perk.DoubleTap },
		new( "speed_cola", "Speed Cola", "Reload twice as fast", 3000, ["zombie_vending_sleight_on", "p6_zm_al_vending_sleight_on"], "mus_perks_speed_sting" ) { Perk = Perk.SpeedCola },
		new( "stamin_up", "Stamin-Up", "Run faster and longer", 2000, ["zombie_vending_marathon_on"], "mus_perks_stamin_sting" ) { Perk = Perk.StaminUp },
		new( "quick_revive", "Quick Revive", "Get back up once", 500, ["zombie_vending_revive_on", "p6_zm_tm_vending_revive_on"], "mus_perks_revive_sting" ) { Perk = Perk.QuickRevive },
		new( "mule_kick", "Mule Kick", "Carry a third gun", 4000, ["zombie_vending_three_gun_on", "p6_zm_al_vending_three_gun_on", "p6_zm_tm_vending_three_gun"], "mus_perks_mulekick_sting" ) { Perk = Perk.MuleKick },
		new( "deadshot", "Deadshot Daiquiri", "Aim at the head, with less kick", 1500, ["p6_zm_al_vending_ads_on"], "mus_perks_deadshot_sting" ) { Perk = Perk.Deadshot },
		new( "phd_flopper", "PhD Flopper", "Explosions and falls don't hurt; dive from high up to blow up", 2000, ["p6_zm_al_vending_nuke_on", "zombie_vending_nuke_on_lo"], "mus_perks_phdflopper_sting" ) { Perk = Perk.Flopper },
		new( "tombstone", "Tombstone Soda", "Come back for your things after you die", 2000, ["zombie_vending_tombstone_on"], "mus_perks_tombstone_sting" ) { Perk = Perk.Tombstone },
		new( "whos_who", "Who's Who", "Go down, and come to your own rescue", 2000, ["p6_zm_vending_chugabud_on"], "mus_perks_whoswho_sting" ) { Perk = Perk.WhosWho },
		new( "electric_cherry", "Electric Cherry", "Reloading shocks zombies around you", 2000, ["p6_zm_vending_electric_cherry_on"], "mus_perks_cherry_sting" ) { Perk = Perk.Cherry },
		new( "vulture_aid", "Vulture Aid", "See through walls, and find more on zombies", 3000, ["p6_zm_vending_vultureaid_on"], "mus_perks_vulture_sting" ) { Perk = Perk.Vulture },
		new( "pack_a_punch", "Pack-a-Punch", "Upgrade the gun in your hands", 5000, ["p6_zm_al_vending_pap_on", "p6_anim_zm_buildable_pap_on"], "mus_perks_packa_sting" ) { Upgrades = true },
		new( "mystery_box", "Mystery Box", "A random gun", 950, ["p6_anim_zm_magic_box", "p6_anim_zm_al_magic_box"], "zmb_lid_open" ) { Surprises = true },
		// The game has these prices in its scripts
		Wall( "m14_zm", "M14", 500 ), Wall( "rottweil72_zm", "Olympia", 500 ), Wall( "mp5k_zm", "MP5", 1000 ), Wall( "beretta93r_zm", "B23R", 1000 ),
		Wall( "ak74u_zm", "AK-74u", 1200 ), Wall( "m16_zm", "M16", 1200 ), Wall( "870mcs_zm", "Remington 870 MCS", 1500 ),
		.. new[] { Wall( "pdw57_zm", "PDW-57", 1000 ), Wall( "svu_zm", "SVU-AS", 1000 ), Wall( "an94_zm", "AN-94", 1200 ), Wall( "lsat_zm", "LSAT", 2000 ), Wall( "uzi_zm", "Uzi", 1500 ), Wall( "thompson_zm", "M1927", 1500 ),
			Wall( "mp40_zm", "MP40", 1300 ), Wall( "mp44_zm", "STG-44", 1400 ), Wall( "ballista_zm", "Ballista", 500 ), Wall( "fiveseven_zm", "Five-seven", 1100 ) }.Select( x => x with { IsUsual = false } ),
		new( "wall_frag", "Frag Grenades", "Hold them to cook", 250, Boards, "" ) { Grenade = Throwable.Frag },
		new( "wall_semtex", "Semtex", "Sticks to zombies", 250, Boards, "" ) { Grenade = Throwable.Semtex },
		new( "wall_claymore", "Claymores", "Two more every round", 1000, Boards, "" ) { Grenade = Throwable.Claymore },
		new( "wall_bowie", "Bowie Knife", "Cuts a lot deeper", 3000, Boards, "" ) { Blade = Blade.Bowie },
		new( "wall_knuckles", "Galvaknuckles", "Knock them out", 6000, Boards, "" ) { Blade = Blade.Knuckles, IsUsual = false }
	];

	static string[] Boards => ["p6_zm_wallbuy_board_01", "p6_zm_wallbuy_board_02"];
	static MachineKind Wall( string gun, string title, int cost ) => new( $"wall_{gun[..^3]}", title, "Ammo is half the price", cost, Boards, "" ) { Gun = gun };

	public static MachineKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );
}
