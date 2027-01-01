namespace IWEngine.ModernWarfare2;

/// <summary>What killing several people in one life is good for.</summary>
/// <param name="Kills">How many it takes.</param>
/// <param name="Weapon">What is in the hands while it's called for, or null.</param>
/// <param name="Earned">What the announcer says when someone gets it.</param>
sealed record Streak( string Id, int Kills, string Title, string About, string EarnedText, string Sound, string Earned, string Ours, string Theirs, string Weapon, int Score, string Icon, string CrateIcon, string PadIcon )
{
	public const string Uav = "uav", CounterUav = "counter_uav", Airdrop = "airdrop", Sentry = "airdrop_sentry_minigun", Predator = "predator_missile", Airstrike = "precision_airstrike", Harrier = "harrier_airstrike", Heli = "helicopter",
		MegaAirdrop = "airdrop_mega", PaveLow = "helicopter_flares", Stealth = "stealth_airstrike", Gunner = "helicopter_minigun", Gunship = "ac130", Emp = "emp", Nuke = "nuke";

	/// <summary>In the order that the game's menu has them.</summary>
	static string[] Order => [Uav, Airdrop, CounterUav, Sentry, Predator, Airstrike, Harrier, Heli, MegaAirdrop, PaveLow, Stealth, Gunner, Gunship, Emp, Nuke];
	/// <summary>Everyone has these from the start.</summary>
	public static string[] First => [Uav, Predator, Heli];
	public const int Slots = 3;

	static string[][] _source;
	static Streak[] _all = [];

	public static Streak[] All
	{
		get
		{
			if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount mount || mount.TableOf( "mp/killstreaktable.csv" ) is not { } table || table == _source ) return _all;
			_source = table;
			string words( string name ) => mount.TextOf( name )?.Trim() ?? "";
			return _all = table.Where( x => x.Length > 16 && Order.Contains( x[1] ) ).DistinctBy( x => x[1] ).Select( x => new Streak( x[1], x[4].ToInt(), words( x[2] ), words( x[3] ), words( x[6] ), x[7], x[8], x[9], x[10], x[12], x[13].ToInt(), x[14], x[15], x[16] ) )
				.OrderBy( x => Array.IndexOf( Order, x.Id ) ).ToArray();
		}
	}

	public static Streak Get( string id ) => All.FirstOrDefault( x => x.Id == id );
}
