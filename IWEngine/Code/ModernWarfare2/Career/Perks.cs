namespace IWEngine.ModernWarfare2;

/// <summary>Where in a class something goes.</summary>
enum PerkSlot { None, One, Two, Three, Death, Gear, Pro }

/// <param name="Pro">What it turns into once its challenge is far enough, or null.</param>
/// <param name="Deaths">How many deaths in a row it takes, for what only helps those who need it.</param>
sealed record Perk( string Id, PerkSlot Slot, string Title, string About, string Icon, string Pro, string ProTitle, int Deaths );

/// <summary>The game's perks, equipment and deathstreaks, by its own table, and what they do.</summary>
static class Perks
{
	public const string Marathon = "specialty_marathon", FastMantle = "specialty_fastmantle", SleightOfHand = "specialty_fastreload", QuickDraw = "specialty_quickdraw", Scavenger = "specialty_scavenger", ExtraAmmo = "specialty_extraammo",
		OneManArmy = "specialty_onemanarmy", QuickChange = "specialty_omaquickchange", Bling = "specialty_bling", SecondBling = "specialty_secondarybling",
		StoppingPower = "specialty_bulletdamage", ArmorPiercing = "specialty_armorpiercing", Lightweight = "specialty_lightweight", QuickSprint = "specialty_fastsprintrecovery", Hardline = "specialty_hardline", Rollover = "specialty_rollover",
		ColdBlooded = "specialty_coldblooded", SpyGame = "specialty_spygame", DangerClose = "specialty_explosivedamage", DangerCloser = "specialty_dangerclose",
		Commando = "specialty_extendedmelee", NoFall = "specialty_falldamage", SteadyAim = "specialty_bulletaccuracy", IronLungs = "specialty_holdbreath", Scrambler = "specialty_localjammer", DelayMine = "specialty_delaymine",
		Ninja = "specialty_heartbreaker", DeadSilence = "specialty_quieter", BombSquad = "specialty_detectexplosive", Amplify = "specialty_selectivehearing", LastStand = "specialty_pistoldeath", LastStandGear = "specialty_laststandoffhand",
		Martyrdom = "specialty_grenadepulldeath", Painkiller = "specialty_combathigh", FinalStand = "specialty_finalstand", Copycat = "specialty_copycat",
		Insertion = "specialty_tacticalinsertion", BlastShield = "specialty_blastshield";

	/// <summary>By how much each of them changes things, from the game's own settings.</summary>
	public const float BulletMore = 1.4f, BlastMore = 1.4f, StreakMore = 2, ShieldLess = 0.45f, PainLess = 1 / 3f, ReloadLess = 0.5f, AimLess = 0.5f, SpreadLess = 0.65f, SpeedMore = 1.07f, BreathMore = 5, QuietSteps = 0.2f, LoudSteps = 2.5f;

	static string[][] _source;
	static Perk[] _all = [];

	public static Perk[] All
	{
		get
		{
			if ( Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount mount || mount.TableOf( "mp/perktable.csv" ) is not { } table || table == _source ) return _all;
			_source = table;
			string words( string name ) => mount.TextOf( name )?.Trim() ?? "";
			return _all = table.Where( x => x.Length > 9 && int.TryParse( x[0], out _ ) && x[1] is not ("specialty_null" or "specialty_c4death") && !x[1].StartsWith( '_' ) ).Select( x =>
			{
				var slot = x[5] switch { "perk1" => PerkSlot.One, "perk2" => PerkSlot.Two, "perk3" => PerkSlot.Three, "perk4" => PerkSlot.Death, "equipment" => PerkSlot.Gear, _ => PerkSlot.Pro };
				return new Perk( x[1], slot, words( x[2] ), words( x[4] ), x[3], x[8] is "" or "specialty_null" ? null : x[8], words( x[9] ), slot == PerkSlot.Death ? x[6].ToInt() : 0 );
			} ).ToArray();
		}
	}

	public static Perk Get( string id ) => All.FirstOrDefault( x => x.Id == id );
	public static Perk[] In( PerkSlot slot ) => All.Where( x => x.Slot == slot ).ToArray();

	/// <summary>The weapon that someone gets for a piece of equipment, or null.</summary>
	public static string GunOf( string gear ) => gear?.EndsWith( "_mp" ) == true ? gear : gear == Insertion ? "flare_mp" : null;
}
