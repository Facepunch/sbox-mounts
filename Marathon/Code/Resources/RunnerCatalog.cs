namespace Marathon;

/// <summary>
/// The runner shells and their skins. The game has a model for every skin and builds the rest of the body from pieces the
/// skin's own record names: a head, hair or headgear, a shirt tied round the waist. Which shell a body belongs to follows
/// from the skeleton it is skinned to; the skins' names aren't in the files that are read and follow
/// marathondb.gg/runner-skins. See docs/enemies.md.
/// </summary>
internal static class RunnerCatalog
{
	/// <param name="Pieces">What is worn with the body, each with the skeleton it is skinned to (0: none known).</param>
	internal sealed record Skin( string Shell, string Name, uint Body, uint Skeleton, (uint Model, uint Skeleton)[] Pieces );

	internal const string Group = "Marathon Runners", Faction = "runner";

	/// <summary>The animation rig that goes with each skeleton.</summary>
	static readonly Dictionary<uint, uint> Rigs = new()
	{
		[0x80AA0D7A] = 0x80AA0EBE,
		[0x80AA11F9] = 0x80AA1264,
		[0x80AA1278] = 0x80AA12ED,
		[0x80AA12FF] = 0x80AA1342,
		[0x80AA1C35] = 0x80AA1C4C,
		[0x80AA1353] = 0x80AA1378,
		[0x80AA1425] = 0x80AA145A,
		[0x80AA154A] = 0x80AA1568,
		[0x80AA2271] = 0x80AA2274,
	};

	/// <summary>
	/// The third-person set for rifles, by the names recovered from the clips' hashes: combat_rifle_idle, _idle_aim, _walk_front,
	/// _run_front, _sprint_front, _airborne, _dodge_left, _fire_1; the melee is combat_knife_melee_strike_1 and 2.
	/// The deaths have no known names: they are those that start standing and end on the ground.
	/// </summary>
	static readonly EnemyClips Clips = new()
	{
		Idle = 0x80A76054,
		Aim = 0x80A762FA,
		Look = 0x80A76315,
		Walk = [0x80A76362, 0x80A76433, 0x80A76212, 0x80A76153],
		Run = [0x80A7629D, 0x80A76168, 0x80A760DB, 0x80A760FA],
		Sprint = 0x80A763A6,
		Airborne = 0x80A76163,
		EvadeLeft = 0x80A7614C,
		EvadeRight = 0x80A764D2,
		Fire = 0x80A76133,
		Melee = [0x80A762C5, 0x80A760EF],
		Flinches = [0x80A762AA, 0x80A76435, 0x80A76187],
		Deaths = [0x80A7615B, 0x80A76162, 0x80A76384, 0x80A76487, 0x80A76506, 0x80A76562, 0x80A760EE],
	};

	/// <summary>What each shell carries. The mount's own: nothing found ties a gun to a shell.</summary>
	static string Weapon( string shell ) => shell switch
	{
		"Assassin" => "BRRT SMG",
		"Destroyer" => "Demolition HMG",
		"Recon" => "Impact HAR",
		"Rook" => "Overrun AR",
		"Thief" => "Bully SMG",
		_ => "M77 Assault Rifle",
	};

	internal static readonly Skin[] All =
	[
		// Assassin
		new( "Assassin", "Default", 0x80AB7F5A, 0x80AA0D7A, [(0x80AB7F8E, 0x80AB8000)] ),
		new( "Assassin", "Achromatic Rush", 0x80ABE17F, 0x80AA0D7A, [(0x80ABE1D9, 0x80AB8000)] ),
		new( "Assassin", "Anti-Caution", 0x80AB80DC, 0x80AA0D7A, [(0x80AB8129, 0x80AB8000)] ),
		new( "Assassin", "Arata Vectus", 0x80ABB651, 0x80AA0D7A, [(0x80ABB6BE, 0x80AB8000)] ),
		new( "Assassin", "Azazel", 0x80ABDAD0, 0x80AA0D7A, [(0x80ABDB1F, 0x80AB8000)] ),
		new( "Assassin", "Cryo Shift", 0x80ABE4AA, 0x80AA0D7A, [(0x80ABE514, 0x80AB8000)] ),
		new( "Assassin", "Expiration Matrix", 0x80ABE24C, 0x80AA0D7A, [(0x80ABE2A1, 0x80AB8000)] ),
		new( "Assassin", "Fineline-XS", 0x80ABE3E1, 0x80AA0D7A, [(0x80ABE43A, 0x80AB8000)] ),
		new( "Assassin", "Lethal Haze", 0x80ABAE71, 0x80AA0D7A, [(0x80ABAEC8, 0x80AB8000)] ),
		new( "Assassin", "Midnight Decay", 0x80AB83D6, 0x80AA0D7A, [(0x80AB8449, 0x80AB8000)] ),
		new( "Assassin", "Neo Crypt", 0x80ABDC1F, 0x80AA0D7A, [(0x80ABDCA8, 0)] ),
		new( "Assassin", "Protosynth", 0x80AB7E8C, 0x80AA0D7A, [(0x80AB7EF1, 0x80AB8000)] ),
		new( "Assassin", "Refresh Resist", 0x80ABE32E, 0x80AA0D7A, [(0x80ABE381, 0x80AB8000)] ),
		new( "Assassin", "Shadow Index", 0x80AB876C, 0x80AA0D7A, [(0x80AB87E1, 0x80AB8000)] ),
		new( "Assassin", "Syntax Disrupt", 0x80AB95DF, 0x80AA0D7A, [(0x80AB9630, 0x80AB8000)] ),
		new( "Assassin", "The Severed", 0x80ABE00B, 0x80AA0D7A, [(0x80ABE056, 0x80AB8000)] ),
		new( "Assassin", "The Talisman", 0x80ABDCFC, 0x80AA0D7A, [(0x80ABDD64, 0x80AB8000)] ),
		new( "Assassin", "Unlisted 01", 0x80ABD9F5, 0x80AA0D7A, [(0x80ABDA5F, 0x80AB8000)] ),
		new( "Assassin", "Unlisted 02", 0x80ABDDCC, 0x80AA0D7A, [(0x80ABDE22, 0x80ABDE33)] ),
		new( "Assassin", "Unlisted 03", 0x80ABDEA8, 0x80AA0D7A, [(0x80ABDEF2, 0x80ABDE33)] ),
		new( "Assassin", "Unlisted 04", 0x80ABE0C4, 0x80AA0D7A, [(0x80ABE116, 0x80AB8000)] ),
		new( "Assassin", "Unlisted 05", 0x80ABE654, 0x80AA0D7A, [(0x80ABE6C2, 0x80AB8000)] ),
		new( "Assassin", "Vox Nocturna", 0x80ABA1C4, 0x80AA0D7A, [(0x80ABA1FC, 0), (0x80ABA27C, 0x80AB8000)] ),
		new( "Assassin", "Weaverunner", 0x80ABDF4E, 0x80AA0D7A, [(0x80ABDFB3, 0x80AB8000)] ),
		// Destroyer
		new( "Destroyer", "Default", 0x80AB8F95, 0x80AA1278, [(0x80AB8FA1, 0x80AB88D6)] ),
		new( "Destroyer", "Achromatic Rush", 0x80ABD5CB, 0x80AA1278, [(0x80ABD60A, 0x80AB88D6)] ),
		new( "Destroyer", "Anti-Caution", 0x80ABD15F, 0x80AA1278, [(0x80ABD19A, 0x80AB88D6)] ),
		new( "Destroyer", "Cryo Shift", 0x80ABD435, 0x80AA1278, [(0x80ABD479, 0x80AB88D6)] ),
		new( "Destroyer", "Cyber Red", 0x80ABCA07, 0x80AA1278, [(0x80ABCA50, 0x80AB88D6)] ),
		new( "Destroyer", "Expiration Matrix", 0x80AB8F00, 0x80AA1278, [(0x80AB8F2F, 0x80AB88D6)] ),
		new( "Destroyer", "Fineline-XS", 0x80ABCF12, 0x80AA1278, [(0x80ABCF49, 0x80AB88D6)] ),
		new( "Destroyer", "Fulcrum D01", 0x80ABCD87, 0x80AA1278, [(0x80ABCDD1, 0x80AB88D6)] ),
		new( "Destroyer", "Glacial Impact", 0x80ABCAA6, 0x80AA1278, [(0x80ABCAE3, 0x80AB88D6)] ),
		new( "Destroyer", "Ikari Yokai", 0x80ABA45F, 0x80AA1278, [(0x80ABA4AB, 0x80AB88D6)] ),
		new( "Destroyer", "Midnight Decay", 0x80ABB884, 0x80AA1278, [(0x80ABB8D2, 0x80AB88D6)] ),
		new( "Destroyer", "Refresh Resist", 0x80ABD03F, 0x80AA1278, [(0x80ABD070, 0x80AB88D6)] ),
		new( "Destroyer", "Shadow Index", 0x80ABCB6E, 0x80AA1278, [(0x80ABCBAC, 0x80AB88D6)] ),
		new( "Destroyer", "Syntax Disrupt", 0x80ABCFA2, 0x80AA1278, [(0x80ABCFDB, 0x80AB88D6)] ),
		new( "Destroyer", "The Severed", 0x80ABD38C, 0x80AA1278, [(0x80ABD3CB, 0x80AB88D6)] ),
		new( "Destroyer", "Unlisted 01", 0x80ABC7DC, 0x80AA1278, [(0x80ABC824, 0x80AB88D6)] ),
		new( "Destroyer", "Unlisted 02", 0x80ABC8AD, 0x80AA1278, [(0x80ABC8F3, 0x80AB88D6)] ),
		new( "Destroyer", "Unlisted 03", 0x80ABC954, 0x80AA1278, [(0x80ABC99E, 0x80AB88D6)] ),
		new( "Destroyer", "Unlisted 04", 0x80ABCE8E, 0x80AA1278, [] ),
		new( "Destroyer", "Unlisted 05", 0x80ABD771, 0x80AA1278, [(0x80ABD7B5, 0x80AB88D6), (0x80ABD7E7, 0)] ),
		new( "Destroyer", "Vox Nocturna", 0x80ABD662, 0x80AA1278, [(0x80ABD698, 0x80AB88D6)] ),
		new( "Destroyer", "Weaverunner", 0x80ABD0C4, 0x80AA1278, [(0x80ABD0FD, 0x80AB88D6)] ),
		// Grey
		// Bishop
		new( "Bishop", "Default", 0x80AB7AE2, 0x80AA1425, [(0x80AB7B0D, 0)] ),
		new( "Bishop", "Anti-Caution", 0x80AC0C0A, 0x80AA1425, [(0x80AC0C37, 0)] ),
		new( "Bishop", "Cryo Shift", 0x80AC0CC8, 0x80AA1425, [(0x80AC0CD4, 0)] ),
		new( "Bishop", "Expiration Matrix", 0x80AB7BD8, 0x80AA1425, [(0x80AB7C01, 0)] ),
		new( "Bishop", "Fineline-XS", 0x80AC0B51, 0x80AA1425, [(0x80AC0B7A, 0)] ),
		new( "Bishop", "Refresh Resist", 0x80AC0A9E, 0x80AA1425, [(0x80AC0AC1, 0)] ),
		new( "Bishop", "Shadow Index", 0x80AC09F0, 0x80AA1425, [(0x80AC0A19, 0)] ),
		new( "Bishop", "Syntax Disrupt", 0x80ABA548, 0x80AA1425, [(0x80ABA565, 0)] ),
		new( "Bishop", "The Severed", 0x80AC0910, 0x80AA1425, [(0x80AC0937, 0)] ),
		new( "Bishop", "Unlisted 01", 0x80ABA0CC, 0x80AA1425, [(0x80ABA10C, 0)] ),
		// Recon
		new( "Recon", "Default", 0x80ABBF15, 0x80AA1353, [(0x80ABBF63, 0x80AB7FD4)] ),
		new( "Recon", "Achromatic Rush", 0x80ABD4F8, 0x80AA1353, [(0x80ABD550, 0x80AB7FD4)] ),
		new( "Recon", "Anti-Caution", 0x80ABFCF3, 0x80AA1353, [(0x80ABFD54, 0x80AB7FD4)] ),
		new( "Recon", "Arata Vectus", 0x80ABF98C, 0x80AA1353, [(0x80ABF9F7, 0x80AB7FD4)] ),
		new( "Recon", "Carbon Bloom", 0x80ABF617, 0x80AA1353, [(0x80ABF67C, 0x80AB7FD4)] ),
		new( "Recon", "Cryo Shift", 0x80ABFF75, 0x80AA1353, [(0x80ABFFD7, 0x80AB7FD4)] ),
		new( "Recon", "Expiration Matrix", 0x80ABD2DF, 0x80AA1353, [(0x80ABD336, 0x80AB7FD4)] ),
		new( "Recon", "Fineline-XS", 0x80ABFB5B, 0x80AA1353, [(0x80ABFBB8, 0x80AB7FD4)] ),
		new( "Recon", "Luxe Palace", 0x80ABF86D, 0x80AA1353, [(0x80ABF8DC, 0x80AB7FD4)] ),
		new( "Recon", "Neo Cortex", 0x80ABFA68, 0x80AA1353, [(0x80ABFAE9, 0)] ),
		new( "Recon", "Refresh Resist", 0x80ABD202, 0x80AA1353, [(0x80ABD259, 0x80AB7FD4)] ),
		new( "Recon", "Shadow Index", 0x80ABF6EE, 0x80AA1353, [(0x80ABF735, 0x80AB7FD4)] ),
		new( "Recon", "Syntax Disrupt", 0x80ABFC2C, 0x80AA1353, [(0x80ABFC87, 0x80AB7FD4)] ),
		new( "Recon", "Terminus", 0x80AC0045, 0x80AA1353, [(0x80AC00A1, 0x80AB7FD4)] ),
		new( "Recon", "The Severed", 0x80ABFDB6, 0x80AA1353, [(0x80ABFE19, 0x80AB7FD4)] ),
		new( "Recon", "Unlisted 01", 0x80ABFE98, 0x80AA1353, [(0x80ABFF02, 0x80AB7FD4)] ),
		new( "Recon", "Weaverunner", 0x80ABBE26, 0x80AA1353, [(0x80ABBE83, 0x80AB7FD4)] ),
		new( "Recon", "White Rabbit", 0x80ABF79E, 0x80AA1353, [(0x80ABF806, 0x80AB7FD4)] ),
		// Rook
		new( "Rook", "Default", 0x80AB8A2D, 0x80AA0D7A, [] ),
		new( "Rook", "Anti-Caution", 0x80ABADFD, 0x80AA0D7A, [] ),
		new( "Rook", "Expiration Matrix", 0x80ABACF2, 0x80AA0D7A, [] ),
		new( "Rook", "Fineline-XS", 0x80AC0343, 0x80AA0D7A, [] ),
		new( "Rook", "Refresh Resist", 0x80AC02CE, 0x80AA0D7A, [] ),
		new( "Rook", "Shadow Index", 0x80AC03BA, 0x80AA0D7A, [] ),
		new( "Rook", "Syntax Disrupt", 0x80AC0255, 0x80AA0D7A, [] ),
		new( "Rook", "The Severed", 0x80ABAD88, 0x80AA0D7A, [] ),
		new( "Rook", "Unlisted 01", 0x80ABCCFC, 0x80AA0D7A, [] ),
		new( "Rook", "Unlisted 02", 0x80AC0122, 0x80AA0D7A, [] ),
		new( "Rook", "Unlisted 03", 0x80AC01C4, 0x80AA0D7A, [] ),
		// Sentinel
		new( "Sentinel", "Default", 0x80AB8BCC, 0x80AA0D7A, [] ),
		new( "Sentinel", "Anti-Caution", 0x80AC045C, 0x80AA0D7A, [] ),
		new( "Sentinel", "Arata Vectus", 0x80ABC5B7, 0x80AA0D7A, [] ),
		new( "Sentinel", "Cryo Shift", 0x80AB8E80, 0x80AA0D7A, [] ),
		new( "Sentinel", "Expiration Matrix", 0x80ABDB8B, 0x80AA0D7A, [] ),
		new( "Sentinel", "Fineline-XS", 0x80AC0769, 0x80AA0D7A, [] ),
		new( "Sentinel", "Refresh Resist", 0x80AC06DB, 0x80AA0D7A, [] ),
		new( "Sentinel", "Retro Remix", 0x80AC051F, 0x80AA0D7A, [] ),
		new( "Sentinel", "Shadow Index", 0x80AC07EB, 0x80AA0D7A, [] ),
		new( "Sentinel", "Syntax Disrupt", 0x80AC0649, 0x80AA0D7A, [] ),
		new( "Sentinel", "Terminus", 0x80AB8DD5, 0x80AA0D7A, [] ),
		new( "Sentinel", "The Severed", 0x80AC05B9, 0x80AA0D7A, [] ),
		new( "Sentinel", "Unlisted 01", 0x80AB9197, 0x80AA0D7A, [(0x80AB91DD, 0)] ),
		new( "Sentinel", "Unlisted 02", 0x80AC0869, 0x80AA0D7A, [] ),
		// Thief
		new( "Thief", "Default", 0x80ABEDD4, 0x80AA11F9, [(0x80ABEE61, 0x80AB892B), (0x80ABEE28, 0x80AB8910)] ),
		new( "Thief", "Achromatic Rush", 0x80ABC048, 0x80AA11F9, [(0x80ABC0E1, 0x80AB892B), (0x80ABC0A8, 0x80AB8910)] ),
		new( "Thief", "Acid Abyss", 0x80ABEBA0, 0x80AA11F9, [(0x80ABEC50, 0x80AB892B), (0x80ABEC11, 0x80AB8910)] ),
		new( "Thief", "Anti-Caution", 0x80ABECBD, 0x80AA11F9, [(0x80ABED14, 0x80AB892B), (0x80ABED51, 0x80AB8910)] ),
		new( "Thief", "Arista Atrax", 0x80ABC16D, 0x80AA11F9, [(0x80ABC1F4, 0x80AB892B), (0x80ABC1BB, 0x80AB8910)] ),
		new( "Thief", "Cryo Shift", 0x80ABF500, 0x80AA11F9, [(0x80ABF56A, 0x80AB892B), (0x80ABF5A3, 0x80AB8910)] ),
		new( "Thief", "Endoflex", 0x80AB9F80, 0x80AA11F9, [(0x80ABA028, 0x80AB892B), (0x80AB9FD6, 0x80AB8910)] ),
		new( "Thief", "Expiration Matrix", 0x80ABEFCB, 0x80AA11F9, [(0x80ABF024, 0x80AB892B), (0x80ABF061, 0x80AB8910)] ),
		new( "Thief", "Fineline-XS", 0x80ABF1BD, 0x80AA11F9, [(0x80ABF24F, 0x80AB892B), (0x80ABF20F, 0x80AB8910)] ),
		new( "Thief", "Kasha Yokai", 0x80AB756D, 0x80AA11F9, [(0x80AB75D5, 0x80AB892B), (0x80AB75F8, 0)] ),
		new( "Thief", "Midnight Decay", 0x80ABD8E9, 0x80AA11F9, [(0x80ABD992, 0x80AB892B), (0x80ABD94F, 0x80AB8910)] ),
		new( "Thief", "Refresh Resist", 0x80ABF0C4, 0x80AA11F9, [(0x80ABF121, 0x80AB892B), (0x80ABF158, 0x80AB8910)] ),
		new( "Thief", "Shadow Index", 0x80ABE73D, 0x80AA11F9, [(0x80ABE7BF, 0x80AB892B), (0x80ABE79E, 0x80AB8910)] ),
		new( "Thief", "Slick Getter", 0x80ABE84A, 0x80AA11F9, [(0x80ABE8D2, 0x80AB892B), (0x80ABE8B1, 0x80AB8910)] ),
		new( "Thief", "Syntax Disrupt", 0x80ABEED0, 0x80AA11F9, [(0x80ABEF64, 0x80AB892B), (0x80ABEF27, 0x80AB8910)] ),
		new( "Thief", "The Severed", 0x80ABF2B3, 0x80AA11F9, [(0x80ABF351, 0x80AB892B), (0x80ABF316, 0x80AB8910)] ),
		new( "Thief", "Trespass Protocol", 0x80ABE945, 0x80AA11F9, [(0x80ABE9C5, 0x80AB892B), (0x80ABE9A4, 0x80AB8910)] ),
		new( "Thief", "Unlisted 01", 0x80ABA2E8, 0x80AA11F9, [(0x80ABA3A9, 0x80AB892B), (0x80ABA365, 0x80AB8910), (0x80ABA328, 0x80ABA31F)] ),
		new( "Thief", "Unlisted 02", 0x80ABC2C7, 0x80AA11F9, [(0x80ABC365, 0x80AB892B), (0x80ABC31B, 0x80AB8910)] ),
		new( "Thief", "Vox Nocturna", 0x80AB9257, 0x80AA11F9, [(0x80AB92EE, 0x80AB892B), (0x80AB92B5, 0x80AB8910)] ),
		new( "Thief", "Weaverunner", 0x80ABF3B3, 0x80AA11F9, [(0x80ABF443, 0x80AB892B), (0x80ABF40E, 0x80AB8910)] ),
		new( "Thief", "White Rabbit", 0x80ABEA48, 0x80AA11F9, [(0x80ABEAFF, 0x80AB892B), (0x80ABEAB5, 0x80AB8910)] ),
		// Triage
		new( "Triage", "Default", 0x80AB8AD4, 0x80AA12FF, [(0x80AB8B38, 0x80ABB1E5)] ),
		new( "Triage", "Anti-Caution", 0x80ABB371, 0x80AA12FF, [(0x80ABB3C8, 0x80ABB1E5)] ),
		new( "Triage", "Arata Vectus", 0x80ABB762, 0x80AA12FF, [(0x80ABB7B9, 0x80ABB1E5)] ),
		new( "Triage", "Astrophage 356", 0x80AB9510, 0x80AA12FF, [(0x80AB956A, 0x80ABB1E5)] ),
		new( "Triage", "Cryo Shift", 0x80ABC3EA, 0x80AA12FF, [(0x80ABC44A, 0x80ABB1E5)] ),
		new( "Triage", "Cyanosis", 0x80AB7D89, 0x80AA12FF, [(0x80AB7DF1, 0x80ABB1E5)] ),
		new( "Triage", "Expiration Matrix", 0x80ABB2A4, 0x80AA12FF, [(0x80ABB2EF, 0x80ABB1E5)] ),
		new( "Triage", "Fineline-XS", 0x80ABBB43, 0x80AA12FF, [(0x80ABBBA6, 0x80ABB1E5)] ),
		new( "Triage", "Overdrive-TSL", 0x80AB8CDF, 0x80AA12FF, [(0x80AB8D4D, 0x80ABB1E5)] ),
		new( "Triage", "Refresh Resist", 0x80ABB06B, 0x80AA12FF, [(0x80ABB0C4, 0x80ABB1E5)] ),
		new( "Triage", "Shadow Index", 0x80ABBD63, 0x80AA12FF, [(0x80ABBDB0, 0x80ABB1E5)] ),
		new( "Triage", "Sigil", 0x80ABB566, 0x80AA12FF, [(0x80ABB5D2, 0x80ABB1E5)] ),
		new( "Triage", "Syntax Disrupt", 0x80ABB14E, 0x80AA12FF, [(0x80ABB1A7, 0x80ABB1E5)] ),
		new( "Triage", "Terminus", 0x80ABC671, 0x80AA12FF, [(0x80ABC6B8, 0x80ABB1E5)] ),
		new( "Triage", "The Severed", 0x80ABBBFE, 0x80AA12FF, [(0x80ABBC44, 0x80ABB1E5)] ),
		new( "Triage", "Unlisted 01", 0x80AB7C9C, 0x80AA12FF, [(0x80AB7CDD, 0x80ABB1E5)] ),
		new( "Triage", "Unlisted 02", 0x80ABB995, 0x80AA12FF, [(0x80ABBA03, 0x80ABB1E5)] ),
		new( "Triage", "Unlisted 03", 0x80ABBF8E, 0x80AA1C35, [] ),
		new( "Triage", "Vox Nocturna", 0x80ABC4CE, 0x80AA12FF, [(0x80ABC51A, 0x80ABB1E5)] ),
		new( "Triage", "Weaverunner", 0x80ABBCA2, 0x80AA12FF, [(0x80ABBCEF, 0x80ABB1E5)] ),
		// Vandal
		new( "Vandal", "Default", 0x80AB8FFD, 0x80AA154A, [(0x80AB9029, 0), (0x80AB9088, 0x80AB8831), (0x80AB9071, 0x80AB885D)] ),
		new( "Vandal", "Achromatic Rush", 0x80AB77D3, 0x80AA154A, [(0x80AB7805, 0), (0x80AB78A2, 0x80AB8831), (0x80AB785F, 0)] ),
		new( "Vandal", "Anti-Caution", 0x80ABA826, 0x80AA154A, [(0x80ABA854, 0), (0x80ABA8D8, 0x80AB8831), (0x80ABA89B, 0x80AB885D)] ),
		new( "Vandal", "Crash Casket", 0x80AB84D4, 0x80AA154A, [(0x80AB8506, 0), (0x80AB85A0, 0x80AB8831), (0x80AB855F, 0x80AB885D)] ),
		new( "Vandal", "Cryo Shift", 0x80ABABC2, 0x80AA154A, [(0x80ABABF0, 0), (0x80ABAC8F, 0), (0x80ABAC4E, 0x80AB885D)] ),
		new( "Vandal", "Expiration Matrix", 0x80AB769E, 0x80AA154A, [(0x80AB76CA, 0), (0x80AB771D, 0x80AB8831), (0x80AB774E, 0x80AB885D)] ),
		new( "Vandal", "Fineline-XS", 0x80AB9925, 0x80AA154A, [(0x80AB9951, 0), (0x80AB99CF, 0x80AB8831), (0x80AB9990, 0x80AB885D)] ),
		new( "Vandal", "Grim Menace", 0x80AB863B, 0x80AA154A, [(0x80AB866B, 0), (0x80AB86FB, 0x80AB8831), (0x80AB86BE, 0x80AB885D)] ),
		new( "Vandal", "Midnight Decay", 0x80AB828B, 0x80AA154A, [(0x80AB82C3, 0), (0x80AB8374, 0x80AB8831), (0x80AB832F, 0x80AB885D)] ),
		new( "Vandal", "Monoclast", 0x80AB97F0, 0x80AA154A, [(0x80AB981E, 0), (0x80AB98B6, 0x80AB8831), (0x80AB986B, 0x80AB885D)] ),
		new( "Vandal", "Refresh Resist", 0x80ABA96A, 0x80AA154A, [(0x80ABA996, 0), (0x80ABAA1A, 0x80AB8831), (0x80ABA9DF, 0x80AB885D)] ),
		new( "Vandal", "Shadow Index", 0x80AB794B, 0x80AA154A, [(0x80AB797B, 0), (0x80AB79EE, 0x80AB8831), (0x80AB79C9, 0x80AB885D)] ),
		new( "Vandal", "Syntax Disrupt", 0x80ABA5DC, 0x80AA154A, [(0x80ABA608, 0), (0x80ABA67E, 0x80AB8831), (0x80ABA645, 0x80AB885D)] ),
		new( "Vandal", "Terminus", 0x80AB72A6, 0x80AA154A, [(0x80AB72D6, 0), (0x80AB737D, 0x80AB8831), (0x80AB7344, 0x80AB885D)] ),
		new( "Vandal", "The Severed", 0x80AB9A2F, 0x80AA154A, [(0x80AB9A5F, 0), (0x80AB9AF1, 0x80AB8831), (0x80AB9AB2, 0x80AB885D)] ),
		new( "Vandal", "Unlisted 01", 0x80AB9391, 0x80AA154A, [(0x80AB93BF, 0), (0x80AB945A, 0x80AB8831), (0x80AB9411, 0x80AB885D)] ),
		new( "Vandal", "Unlisted 02", 0x80AB9DCC, 0x80AA154A, [(0x80AB9E04, 0), (0x80AB9E94, 0), (0x80AB9E68, 0x80AB885D)] ),
		new( "Vandal", "Vox Nocturna", 0x80AB96BF, 0x80AA154A, [(0x80AB96EF, 0), (0x80AB977E, 0x80AB8831), (0x80AB973F, 0x80AB885D)] ),
		new( "Vandal", "Weaverunner", 0x80ABA6EE, 0x80AA154A, [(0x80ABA71A, 0), (0x80ABA797, 0x80AB8831), (0x80ABA760, 0x80AB885D)] ),
		new( "Vandal", "White Rabbit", 0x80AB9BCD, 0x80AA154A, [(0x80AB9BFB, 0), (0x80AB9CBF, 0x80AB8831), (0x80AB9C84, 0x80AB885D)] ),
		new( "Vandal", "White Rabbit 2", 0x80AB9D28, 0x80AA154A, [(0x80AB9D56, 0), (0x80AB9CBF, 0x80AB8831), (0x80AB9C84, 0x80AB885D)] ),
	];

	static Dictionary<uint, Skin> _byBody;
	internal static Skin Of( uint body ) => (_byBody ??= All.ToDictionary( x => x.Body )).GetValueOrDefault( body );

	internal static string Title( Skin skin ) => skin.Name == "Default" ? skin.Shell : $"{skin.Shell} {skin.Name}";

	/// <summary>Every skin as something to spawn. The health is a runner's 100; the shield is the mount's.</summary>
	internal static IEnumerable<EnemyKind> Kinds() => All.Select( x => new EnemyKind( $"runner_{x.Body:x8}", Title( x ), Group,
		EnemyRole.Runner, x.Body, x.Skeleton, Rigs[x.Skeleton], 0, 0, 100, x.Shell == "Destroyer" ? 80 : 50, Clips, Weapon( x.Shell ), Shell: x.Shell, Pieces: x.Pieces ) );
}
