namespace Marathon;

/// <summary>How an enemy fights. See docs/enemies.md for where each behaviour comes from.</summary>
public enum EnemyRole { Recruit, Assault, Ghost, Scout, Grenadier, Warden, Tick, Queen, Husk, Praetorian, Compiler, Drone, Turret, Runner }

/// <summary>
/// The enemies' clips, by the names the game gives them (recovered from the clips' name hashes).
/// Directions are front, back, left, right. A tag of 0 means the enemy has none.
/// </summary>
internal sealed record EnemyClips
{
	/// <summary>Stand: how it unfolds, for one whose other clips are changes to the pose that ends in.</summary>
	public uint Stand, Idle, Overlay, Aim, Look, Sprint, Airborne, Land, LandHard, Spawn, Exit;
	public uint[] Walk = [], Run = [], Melee = [], MeleeRun = [];
	public uint TurnLeft, TurnRight, EvadeLeft, EvadeRight, Fire, ChargeFire, StunEnter, StunIdle, StunExit, Throw;
	public uint[] Deaths = [], Flinches = [], Staggers = [], Casts = [];
}

/// <summary>One enemy: its body, its clips and its numbers.</summary>
/// <param name="Look">Which livery it wears, of the ones its model part lists: for most 0 is a standard one and 5 a commander's.</param>
/// <param name="Hover">How far off the ground it hangs, in metres.</param>
/// <param name="Rank">Which of its body's versions it is, by the game's name without "uesc_"; null if there is only one.</param>
/// <param name="Shell">For a runner, the kind of shell.</param>
/// <param name="Pieces">For a runner, what is worn with the body.</param>
/// <param name="Health">From the game's own table where it has one (docs/enemies.md).</param>
internal sealed record EnemyKind( string Id, string Name, string Group, EnemyRole Role, uint Model, uint Skeleton, uint Rig, uint Looks, int Look,
	float Health, float Shield, EnemyClips Clips, string Weapon = null, bool Commander = false, float Size = 1f, float Hover = 0, string Rank = null,
	string Shell = null, (uint Model, uint Skeleton)[] Pieces = null )
{
	/// <summary>What the sheet of hard light in front of it takes before it breaks. Not found in the game: the mount's own numbers.</summary>
	public float Barrier => Role != EnemyRole.Assault ? 0 : Commander ? 500 : 300;

	/// <summary>The hashed name of the version, 0 if there is only one.</summary>
	public uint Version => Rank is null ? 0 : Formats.PartGroups.Hash( $"uesc_{Rank}" );

	/// <summary>The heading it stands under in the spawn menu's list.</summary>
	public string Family => Role switch
	{
		EnemyRole.Assault => "UESC Assault Troopers",
		EnemyRole.Ghost => "UESC Ghosts",
		EnemyRole.Grenadier => "UESC Grenadiers",
		EnemyRole.Scout => "UESC Scouts",
		EnemyRole.Runner => $"Runner: {Shell}",
		_ => Group.Contains( "UESC" ) ? "UESC Others" : "Anomalies",
	};

	public string ModelPath => $"mount://marathon/enemies/{Id}.vmdl";
}

internal static class EnemyCatalog
{
	/// <summary>Told apart by what the body does in them, as their names aren't known: these end on the ground.</summary>
	static readonly uint[] Falls = [0x80A62E63, 0x80A62E67, 0x80A62E7A, 0x80A62E7D, 0x80A62E7E, 0x80A62E7F, 0x80A62E87, 0x80A62EA0, 0x80A62EB1, 0x80A62EC9, 0x80A62EE4, 0x80A62F4A, 0x80A62F57, 0x80A62F58, 0x80A62E76];

	/// <summary>Small jolts laid over whatever else the robot does.</summary>
	static readonly uint[] Jolts = [0x80A62ED7, 0x80A62EDE, 0x80A62F42];

	/// <summary>Knocked back, and up again.</summary>
	static readonly uint[] Knocks = [0x80A62E75, 0x80A62F6F, 0x80A62F85, 0x80A62EE5];

	/// <summary>Holding a rifle ready: the robots' main set. It drives only what all of them have.</summary>
	static readonly EnemyClips Rifle = new()
	{
		Idle = 0x80AB0262,
		Aim = 0x80A62EFF,
		Look = 0x80A62DC6,
		Walk = [0x80A62E62, 0x80A62ED8, 0x80A62EA3, 0x80A62F33],
		Run = [0x80A62F14, 0x80A6305F, 0x80A62E8E, 0x80A62EA1],
		Sprint = 0x80A62F46,
		TurnLeft = 0x80A62E97,
		TurnRight = 0x80A62E5C,
		EvadeLeft = 0x80A62E78,
		EvadeRight = 0x80A62EAD,
		Airborne = 0x80A62FBE,
		Land = 0x80A63301,
		LandHard = 0x80A62F28,
		Melee = [0x80A62E68],
		Fire = 0x80A62EC4,
		Deaths = Falls,
		Flinches = Jolts,
		Staggers = Knocks,
	};

	/// <summary>The trooper's own: a third arm on its back holds the shield out in front, and bashes with it.</summary>
	static readonly EnemyClips ShieldBearer = new()
	{
		Idle = 0x80A63022,
		Aim = 0x80A62F3B,
		Look = 0x80A63067,
		Walk = [0x80A62EE3, 0x80A62F3D, 0x80A62F1D, 0x80A6396F],
		Run = [0x80A62F05, 0x80A62E64, 0x80A62F66, 0x80A62EB6],
		TurnLeft = 0x80A62EC2,
		TurnRight = 0x80A62E7C,
		EvadeLeft = 0x80A62FB6,
		EvadeRight = 0x80A62F24,
		Airborne = 0x80A63035,
		Land = 0x80A62F98,
		Melee = [0x80A62EF8, 0x80A62F7F],
		Fire = 0x80A6340B,
		Deaths = [0x80A62E8C, 0x80A62ECE, 0x80A62ED2, 0x80A62F37, 0x80A62F97, 0x80A63011, 0x80A6302A],
		Flinches = Jolts,
		Staggers = [0x80A62EB9, 0x80A62EF2, 0x80A62FA6],
	};

	/// <summary>Closing in: runs with a melee swing built in.</summary>
	static readonly EnemyClips Close = new()
	{
		Idle = 0x80AB0261,
		Aim = 0x80A62ED6,
		Look = 0x80A62EFC,
		Walk = [0x80A62F10, 0x80A62F63, 0x80A6303F, 0x80A62EFA],
		Run = [0x80A62E79, 0x80A62F92, 0x80A62ECF, 0x80A62DC7],
		TurnLeft = 0x80A62F0B,
		TurnRight = 0x80A62ED0,
		EvadeLeft = 0x80A62E78,
		EvadeRight = 0x80A62EAD,
		Airborne = 0x80A62FBE,
		Land = 0x80A63301,
		LandHard = 0x80A62F28,
		Melee = [0x80A62E68],
		MeleeRun = [0x80A63007, 0x80A62F7B, 0x80A62EC3],
		Fire = 0x80A62EC4,
		Deaths = Falls,
		Flinches = Jolts,
		Staggers = Knocks,
	};

	/// <summary>
	/// The assault trooper's hard light, left out of its body: the sheet, which EnemyShield draws, and the
	/// faint flare round it, which isn't drawn.
	/// </summary>
	public static readonly uint[] HardLight = [0x80A96625, 0x80A96616];

	/// <summary>The launcher on its left arm comes up, fires and goes down again.</summary>
	static readonly EnemyClips Launcher = Rifle with { Throw = 0x80A62ECB };

	/// <summary>Holding a charged long gun.</summary>
	static readonly EnemyClips Marksman = Rifle with
	{
		Aim = 0x80A63015,
		Look = 0x80A62F82,
		EvadeLeft = 0x80A62EFD,
		EvadeRight = 0x80A62EDA,
		ChargeFire = 0x80A6305A,
		Fire = 0x80A62F53,
	};

	static readonly EnemyClips Husk = new()
	{
		Idle = 0x80AB1141,
		Aim = 0x80AB1144,
		Look = 0x80AB1149,
		Walk = [0x80AB1143, 0x80AB113F, 0x80AB1124, 0x80AB1142],
		Sprint = 0x80AB112F,
		Spawn = 0x80AB1147,
		Airborne = 0x80AB113A,
		Land = 0x80AB1157,
		LandHard = 0x80AB1146,
		TurnLeft = 0x80AB1134,
		TurnRight = 0x80AB1135,
		Melee = [0x80AB1127],
		Deaths = [0x80AB1129, 0x80AB113E, 0x80AB114A, 0x80AB114F],
		Flinches = [0x80AB1120, 0x80AB1130],
		Staggers = [0x80AB1145, 0x80AB1126],
	};

	static readonly EnemyClips Praetorian = new()
	{
		Idle = 0x80AB1583,
		Aim = 0x80AB15A0,
		Look = 0x80AB15D1,
		Walk = [0x80AB15C0, 0x80AB15AC, 0x80AB15E2, 0x80AB15AB],
		Run = [0x80AB15D2, 0x80AB1587, 0x80AB15D5, 0x80AB15BA],
		Melee = [0x80AB1592, 0x80AB15DD],
		TurnLeft = 0x80AB15B9,
		TurnRight = 0x80AB15A6,
		Airborne = 0x80AB15C4,
		Land = 0x80AB15B2,
		LandHard = 0x80AB15AF,
		Spawn = 0x80AB15AE,
		Deaths = [0x80AB15DA],
		Staggers = [0x80AB158A, 0x80AB158E],
	};

	static readonly EnemyClips Queen = new()
	{
		Idle = 0x80A97744,
		Overlay = 0x80A97725,
		Aim = 0x80A97741,
		Deaths = [0x80A97718],
		Look = 0x80A97745,
		Walk = [0x80A97750, 0x80A97737, 0x80A97724, 0x80A9772E],
		Run = [0x80A9773A, 0x80A9774F, 0x80A9773E, 0x80A97732],
		Melee = [0x80A9770D, 0x80A97729],
		TurnLeft = 0x80A9770E,
		TurnRight = 0x80A9771B,
		StunEnter = 0x80A97740,
		StunIdle = 0x80A9774E,
		StunExit = 0x80A97752,
		Exit = 0x80A977CF,
		Spawn = 0x80A97742,
		ChargeFire = 0x80A9771E,
		Fire = 0x80A9773F,
	};

	static readonly EnemyClips Compiler = new()
	{
		Idle = 0x80A62AA9,
		Overlay = 0x80A62AA4,
		Spawn = 0x80A62AC2,
		Exit = 0x80A62AC8,
		Land = 0x80A62ABD,
		Deaths = [0x80A62ACC],
		Casts = [0x80A62AB6, 0x80A62AB9],
	};

	// The names of these three's clips aren't known; they are told apart by looks.
	static readonly EnemyClips Tick = new() { Idle = 0x80A97300, Airborne = 0x80A972FF, Walk = [0x80A97303], Fire = 0x80A97301, Flinches = [0x80A972C9], Spawn = 0x80A97302 };
	static readonly EnemyClips Drone = new() { Idle = 0x80A623AB };
	static readonly EnemyClips Turret = new() { Stand = 0x80A97A7B, Idle = 0x80A97A7E, Overlay = 0x80A97A82 };

	const string Uesc = "Marathon UESC", Anomaly = "Marathon Anomalies";

	internal static readonly EnemyKind[] All =
	[
		new( "recruit", "UESC Recruit", Uesc, EnemyRole.Recruit, 0x80A6367F, 0x80A63676, 0x80A636D9, 0x80A636CC, 0, 90, 20, Rifle, "Overrun AR", Rank: "base_recruit" ),
		new( "assault", "UESC Assault Trooper", Uesc, EnemyRole.Assault, 0x80A96637, 0x80A9660C, 0x80A966AE, 0x80A966A2, 0, 360, 60, ShieldBearer, "M77 Assault Rifle", Rank: "elite_assault" ),
		new( "ghost", "UESC Ghost", Uesc, EnemyRole.Ghost, 0x80A62B43, 0x80A62B06, 0x80A62CD0, 0x80A62C34, 3, 105, 40, Close, "WSTR Combat Shotgun", Rank: "elite_ghost" ),
		new( "scout", "UESC Scout", Uesc, EnemyRole.Scout, 0x80A96C7B, 0x80A96C72, 0x80A96CA4, 0x80A9729D, 0, 140, 40, Marksman, "Ares RG", Rank: "elite_sniper" ),
		new( "grenadier", "UESC Grenadier", Uesc, EnemyRole.Grenadier, 0x80A96260, 0x80A961F3, 0x80A96325, 0x80A96318, 0, 320, 60, Launcher, "Demolition HMG", Rank: "elite_grenadier" ),
		new( "assault_cmdr", "UESC Assault Commander", Uesc, EnemyRole.Assault, 0x80A96637, 0x80A9660C, 0x80A966AE, 0x80A966A2, 5, 900, 80, ShieldBearer, "Impact HAR", true, Rank: "miniboss_assault" ),
		new( "assault_boss", "UESC Assault Boss", Uesc, EnemyRole.Assault, 0x80A96637, 0x80A9660C, 0x80A966AE, 0x80A966A2, 10, 5200, 320, ShieldBearer, "Impact HAR", true, Rank: "boss_assault" ),
		new( "ghost_cmdr", "UESC Ghost Commander", Uesc, EnemyRole.Ghost, 0x80A62B43, 0x80A62B06, 0x80A62CD0, 0x80A62C34, 1, 600, 80, Close, "WSTR Combat Shotgun", true, Rank: "miniboss_ghost" ),
		new( "ghost_boss", "UESC Ghost Boss", Uesc, EnemyRole.Ghost, 0x80A62B43, 0x80A62B06, 0x80A62CD0, 0x80A62C34, 10, 4000, 320, Close, "WSTR Combat Shotgun", true, Rank: "boss_ghost" ),
		new( "scout_cmdr", "UESC Scout Commander", Uesc, EnemyRole.Scout, 0x80A96C7B, 0x80A96C72, 0x80A96CA4, 0x80A9729D, 5, 680, 80, Marksman, "Ares RG", true, Rank: "miniboss_sniper" ),
		new( "scout_boss", "UESC Scout Boss", Uesc, EnemyRole.Scout, 0x80A96C7B, 0x80A96C72, 0x80A96CA4, 0x80A9729D, 10, 4400, 320, Marksman, "Ares RG", true, Rank: "boss_sniper" ),
		new( "grenadier_cmdr", "UESC Grenadier Commander", Uesc, EnemyRole.Grenadier, 0x80A96260, 0x80A961F3, 0x80A96325, 0x80A96318, 5, 780, 80, Launcher, "Demolition HMG", true, Rank: "miniboss_grenadier" ),
		new( "grenadier_boss", "UESC Grenadier Boss", Uesc, EnemyRole.Grenadier, 0x80A96260, 0x80A961F3, 0x80A96325, 0x80A96318, 10, 4800, 320, Launcher, "Demolition HMG", true, Rank: "boss_grenadier" ),
		new( "warden", "UESC Warden", Uesc, EnemyRole.Warden, 0x80A62B43, 0x80A62B06, 0x80A62CD0, 0x80A9657D, 10, 4000, 320, Rifle, "Demolition HMG", true, 1.25f, Rank: "boss_ghost" ),
		new( "surveillance_drone", "UESC Surveillance Drone", Uesc, EnemyRole.Drone, 0x80A621F2, 0x80A62192, 0x80A622BE, 0, 0, 1, 220, Drone, Hover: 3.2f ),
		new( "turret", "UESC Turret", Uesc, EnemyRole.Turret, 0x80A97826, 0x80A977ED, 0x80A97831, 0, 0, 180, 0, Turret, "Demolition HMG", Hover: 0.57f ),
		new( "husk", "Anomalous Husk", Anomaly, EnemyRole.Husk, 0x80AB106B, 0x80AB1021, 0x80AB107C, 0, 0, 200, 0, Husk ),
		new( "praetorian", "Anomalous Praetorian", Anomaly, EnemyRole.Praetorian, 0x80AB147F, 0x80AB1406, 0x80AB1496, 0, 0, 2000, 400, Praetorian ),
		new( "tick", "Tick", Anomaly, EnemyRole.Tick, 0x80A96F1B, 0x80A96F10, 0x80A96F4A, 0, 0, 30, 0, Tick ),
		new( "tick_queen", "Tick Queen", Anomaly, EnemyRole.Queen, 0x80A973CE, 0x80A9739D, 0x80A97424, 0, 0, 6000, 0, Queen ),
		new( "compiler", "S'pht Compiler", Anomaly, EnemyRole.Compiler, 0x80A628E5, 0x80A62804, 0x80A62971, 0, 0, 5000, 500, Compiler ),
		.. RunnerCatalog.Kinds(),
	];

	static readonly Dictionary<string, EnemyKind> ById = All.ToDictionary( x => x.Id );

	internal static EnemyKind Find( string id ) => id is null ? null : ById.GetValueOrDefault( id );
}
