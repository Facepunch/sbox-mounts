namespace EvolutionEngine;

/// <summary>Who an enemy fights for. Different sides attack each other.</summary>
public enum NpcSide { Grineer, Corpus, Infested }

/// <summary>
/// An enemy to spawn. The game's agent gives its model, equipment, health and damage. The game picks animations in code that is
/// not in its packages, so those are chosen here.
/// </summary>
internal sealed record NpcDefinition( string Id, string FallbackTitle, NpcSide Side, string Agent )
{
	const string Enemies = "/Lotus/Types/Enemies/";

	/// <summary>The avatar to use when the agent does not say it plainly.</summary>
	public string Avatar { get; init; }
	/// <summary>Attachments that the game adds from the default skin.</summary>
	public string[] MoreParts { get; init; } = [];
	/// <summary>Gives the weapon its own materials instead of those the avatar's version has.</summary>
	public bool HasNewWeapon { get; init; }
	/// <summary>Animations that only this one needs.</summary>
	public (string Name, string Clip, bool Loops)[] MoreClips { get; init; } = [];

	public string Idle { get; init; }
	/// <summary>Stands and fights.</summary>
	public string Combat { get; init; }
	public string Walk { get; init; }
	public string Run { get; init; }
	public string[] Attacks { get; init; }
	public string[] Deaths { get; init; } = [];
	public bool IsMelee { get; init; }
	public bool IsRobot { get; init; }
	/// <summary>When a melee attack hits, as a fraction of its animation.</summary>
	public float HitTime { get; init; } = 0.4f;
	/// <summary>When a gun fires, as a fraction of its animation. The time before that is for charging.</summary>
	public float ShotTime { get; init; }
	/// <summary>Whether it bursts when it dies, so that no body stays behind.</summary>
	public bool Bursts { get; init; }
	/// <summary>How far a melee attack reaches, in metres. The game sweeps the weapon through the animation instead.</summary>
	public float Reach { get; init; } = 2.2f;

	/// <summary>All animations by the name they get in the model.</summary>
	public IEnumerable<(string Name, string Path, bool Loops)> Clips()
	{
		yield return ("idle", Full( Idle ), true);
		yield return ("combat", Full( Combat ), true);
		yield return ("walk", Full( Walk ), true);
		yield return ("run", Full( Run ), true);
		for ( int i = 0; i < Attacks.Length; i++ ) yield return ($"attack{i}", Full( Attacks[i] ), false);
		for ( int i = 0; i < Deaths.Length; i++ ) yield return ($"death{i}", Full( Deaths[i] ), false);
		foreach ( var (name, clip, loops) in MoreClips ) yield return (name, Full( clip ), loops);
	}

	static string Full( string clip ) => $"/Lotus/Animations/{clip}_anim.fbx";

	static readonly string[] SoldierDeaths = ["Grineer/Deaths/GenericDeath01", "Grineer/Deaths/GenericDeath02", "Grineer/Deaths/GenericDeath03", "Grineer/Deaths/DeathFront04"];

	static NpcDefinition Soldier( string id, string title, NpcSide side, string agent, string fire ) => new( id, title, side, Enemies + agent )
	{
		Idle = "Grineer/Movement/Idle",
		Combat = "Grineer/Movement/AimIdle",
		Walk = "Grineer/Movement/WalkForward",
		Run = "Grineer/Movement/JogForward03",
		Attacks = [fire],
		Deaths = SoldierDeaths
	};

	static NpcDefinition Moa( string id, string title, string agent, string fire ) => new( id, title, NpcSide.Corpus, Enemies + agent )
	{
		Idle = "Corpus/Biped/Idle",
		Combat = "Corpus/Biped/AimIdle",
		Walk = "Corpus/Biped/WalkForward",
		Run = "Corpus/Biped/RunForward",
		Attacks = [fire],
		IsRobot = true,
		Deaths = ["Corpus/Biped/Death01", "Corpus/Biped/Death02"]
	};

	public static readonly NpcDefinition[] All =
	[
		Soldier( "grineer_lancer", "Grineer Lancer", NpcSide.Grineer, "Grineer/AIWeek/RifleLancer", "Grineer/Player/Movement/Rifle/FireRifle" ),
		Soldier( "grineer_trooper", "Grineer Trooper", NpcSide.Grineer, "Grineer/AIWeek/ShotgunLancer", "Grineer/Player/Movement/Rifle/FireTnHeavyShotgun" ),
		Soldier( "grineer_heavy_gunner", "Grineer Heavy Gunner", NpcSide.Grineer, "Grineer/AIWeek/MinigunBombard", "Grineer/Player/Movement/HeavyWeapon/Fire" ) with
		{
			Combat = "Grineer/Player/Movement/HeavyWeapon/HeavyAimIdle",
			Walk = "Grineer/Player/Movement/HeavyWeapon/HeavyWalkForward",
			Run = "Grineer/Player/Movement/HeavyWeapon/Sprint"
		},
		Soldier( "grineer_butcher", "Grineer Butcher", NpcSide.Grineer, "Grineer/AIWeek/BladeSawman", "Grineer/Movement/Melee/FlamebladeSwingA" ) with
		{
			IsMelee = true,
			Combat = "Grineer/Player/Movement/Melee/Sword/Idle",
			Walk = "Grineer/Movement/Melee/WalkForward",
			Run = "Grineer/Movement/Melee/JogForward",
			Attacks = ["Grineer/Movement/Melee/FlamebladeSwingA", "Grineer/Movement/Melee/FlamebladeSwingB", "Grineer/Movement/Melee/FlamebladeSwingC"]
		},
		Soldier( "corpus_crewman", "Corpus Crewman", NpcSide.Corpus, "Corpus/Spaceman/AIWeek/RifleSpacemanAgent", "Corpus/Movement/Rifle/Fire" ),
		Soldier( "corpus_prod_crewman", "Corpus Prod Crewman", NpcSide.Corpus, "Corpus/Spaceman/AIWeek/MeleeSpacemanAgent", "Corpus/Melee/Crewman/MeleeTwoHanded" ) with
		{
			IsMelee = true,
			HitTime = 0.28f,
			Combat = "Corpus/Melee/ElectroPod/Idle"
		},
		Moa( "corpus_moa", "Corpus MOA", "Corpus/BipedRobot/AIWeek/LaserCannonBipedAgent", "Corpus/Biped/Fire" ),
		Moa( "corpus_railgun_moa", "Corpus Railgun MOA", "Corpus/BipedRobot/AIWeek/RailgunBipedAgent", "Corpus/Biped/FireBig" ) with { ShotTime = 0.46f },
		new( "infested_charger", "Infested Charger", NpcSide.Infested, Enemies + "Infested/AiWeek/Quadrupeds/Quadruped" )
		{
			IsMelee = true,
			Reach = 2.5f,
			HitTime = 0.8f,
			Idle = "Infested/Quadruped/CombatIdle",
			Combat = "Infested/Quadruped/CombatIdle",
			Walk = "Infested/Quadruped/WalkForward",
			Run = "Infested/Quadruped/RunForward",
			Attacks = ["Infested/Quadruped/Lunge01"],
			Deaths = ["Infested/Quadruped/CombatDeath01", "Infested/Quadruped/CombatDeath02"]
		},
		new( "infested_ancient", "Infested Ancient", NpcSide.Infested, Enemies + "Infested/AiWeek/Ancients/DiseasedAncient" )
		{
			IsMelee = true,
			Reach = 3.5f,
			HitTime = 0.5f,
			Idle = "Infested/DiseasedAncient/Idle",
			Combat = "Infested/DiseasedAncient/Idle",
			Walk = "Infested/DiseasedAncient/Walk",
			Run = "Infested/DiseasedAncient/Run",
			Attacks = ["Infested/DiseasedAncient/CloseStrike"],
			Deaths = ["Infested/DiseasedAncient/Death"]
		},
		new( "infested_crawler", "Infested Crawler", NpcSide.Infested, Enemies + "Infested/AiWeek/Crawlers/MeleeCrawler" )
		{
			IsMelee = true,
			Reach = 1.8f,
			HitTime = 0.58f,
			Idle = "Infested/Crawler/Idle",
			Combat = "Infested/Crawler/Idle",
			Walk = "Infested/Crawler/CrawlForward01",
			Run = "Infested/Crawler/Sprint",
			Attacks = ["Infested/Crawler/AttackSwipeB"],
			Deaths = ["Infested/Crawler/Death"]
		},
		new( "infested_minion", "Infested Minion", NpcSide.Infested, Enemies + "Infested/AiWeek/Quadrupeds/RusherAgent" )
		{
			IsMelee = true,
			Reach = 1.6f,
			Bursts = true,
			Idle = "Infested/Minion/Idle",
			Combat = "Infested/Minion/Idle",
			Walk = "Infested/Minion/RunForward",
			Run = "Infested/Minion/RunForward",
			Attacks = ["Infested/Minion/Attack01", "Infested/Minion/Attack02"],
			Deaths = ["Infested/Minion/Death"]
		}
	];
}
