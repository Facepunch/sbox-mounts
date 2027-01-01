namespace IWEngine.CallOfDuty4;

/// <param name="Slot">Which of the three places it goes in, from 1.</param>
/// <param name="Works">Not everything makes sense here.</param>
sealed record Perk( string Id, int Slot, string Title, string About, string Icon, bool Works );

/// <summary>The game's perks, by its own table, and what they do.</summary>
static class Perks
{
	public const string C4 = "specialty_weapon_c4", Claymore = "specialty_weapon_claymore", Rocket = "specialty_weapon_rpg", Frags = "specialty_fraggrenade", Specials = "specialty_specialgrenade", Bandolier = "specialty_extraammo", BombSquad = "specialty_detectexplosive",
		StoppingPower = "specialty_bulletdamage", Juggernaut = "specialty_armorvest", SleightOfHand = "specialty_fastreload", DoubleTap = "specialty_rof", Overkill = "specialty_twoprimaries", Jammer = "specialty_gpsjammer", SonicBoom = "specialty_explosivedamage",
		Conditioning = "specialty_longersprint", SteadyAim = "specialty_bulletaccuracy", LastStand = "specialty_pistoldeath", Martyrdom = "specialty_grenadepulldeath", DeepImpact = "specialty_bulletpenetration", IronLungs = "specialty_holdbreath", DeadSilence = "specialty_quieter", Eavesdrop = "specialty_parabolic";

	/// <summary>By how much each of them changes things, from the game's own settings.</summary>
	public const float BulletMore = 1.4f, BlastMore = 1.25f, ArmorLess = 0.75f, ReloadLess = 0.5f, ShotLess = 0.75f, SpreadLess = 0.65f, SprintMore = 2, DepthMore = 2, BreathMore = 5, QuietSteps = 0.2f;

	static string[][] _source;
	static Perk[] _all = [];
	/// <summary>In the order that the game's own menu has them.</summary>
	static string[] Order => [C4, Specials, Rocket, Claymore, Frags, Bandolier, BombSquad, StoppingPower, Juggernaut, SleightOfHand, DoubleTap, Overkill, Jammer, SonicBoom, Conditioning, SteadyAim, LastStand, Martyrdom, DeepImpact, IronLungs, DeadSilence, Eavesdrop];

	public static Perk[] All
	{
		get
		{
			if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount mount || mount.TableOf( "mp/statstable.csv" ) is not { } table || table == _source ) return _all;
			_source = table;
			string words( string name ) => mount.TextOf( name )?.Trim() ?? "";
			return _all = table.Where( x => x.Length > 8 && Order.Contains( x[6] ) ).Select( x => new Perk( x[6], x[8] switch { "perk2" => 2, "perk3" => 3, _ => 1 }, words( x[3] ), words( x[7] ), x[6], x[6] != Eavesdrop ) )
				.OrderBy( x => Array.IndexOf( Order, x.Id ) ).ToArray();
		}
	}

	public static Perk Get( string id ) => All.FirstOrDefault( x => x.Id == id );

	/// <summary>What the first slot can hold besides a perk, with how many of it.</summary>
	public static (string Gun, int Count)? ThingOf( string perk ) => perk switch { C4 => (GunKind.C4, 2), Claymore => (GunKind.Claymore, 2), Rocket => ("rpg_mp", 2), _ => null };

	/// <summary>The name that the ranks open it by.</summary>
	public static string LockOf( string perk ) => ThingOf( perk ) is { Gun: var gun } ? gun : perk;
}
