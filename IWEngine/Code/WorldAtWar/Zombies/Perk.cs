namespace IWEngine.WorldAtWar;

[Flags]
public enum Perk { None = 0, Juggernog = 1, QuickRevive = 2, SpeedCola = 4, DoubleTap = 8 }

/// <summary>What perks do.</summary>
static class Perks
{
	public const float NormalHealth = 100, JuggernogHealth = 160;
	public const float SpeedColaReload = 0.5f, DoubleTapDelay = 0.75f;

	public static Perk[] All => [Perk.Juggernog, Perk.QuickRevive, Perk.SpeedCola, Perk.DoubleTap];

	/// <summary>A perk by what the game's scripts call it.</summary>
	public static Perk Find( string name ) => name switch { "specialty_armorvest" => Perk.Juggernog, "specialty_quickrevive" => Perk.QuickRevive, "specialty_fastreload" => Perk.SpeedCola, "specialty_rof" => Perk.DoubleTap, _ => Perk.None };

	public static int CostOf( Perk perk ) => perk switch { Perk.Juggernog => 2500, Perk.QuickRevive => 1500, Perk.SpeedCola => 3000, Perk.DoubleTap => 2000, _ => 5000 };
	public static string TitleOf( Perk perk ) => perk switch { Perk.Juggernog => "Juggernog", Perk.QuickRevive => "Quick Revive", Perk.SpeedCola => "Speed Cola", Perk.DoubleTap => "Double Tap Root Beer", _ => "Pack-a-Punch" };
	static string TuneOf( Perk perk ) => perk switch { Perk.Juggernog => "mx_jugger", Perk.QuickRevive => "mx_revive", Perk.SpeedCola => "mx_speed", Perk.DoubleTap => "mx_doubletap", _ => "mx_packa" };
	/// <summary>What its machine sings now and then.</summary>
	public static string JingleOf( Perk perk ) => $"{TuneOf( perk )}_jingle";
	/// <summary>The end of that, for those who buy it.</summary>
	public static string StingOf( Perk perk ) => $"{TuneOf( perk )}_sting";

	/// <summary>The game's picture of it.</summary>
	public static string Icon( Perk perk ) => perk switch { Perk.Juggernog => "specialty_juggernaut_zombies", Perk.SpeedCola => "specialty_fastreload_zombies", Perk.DoubleTap => "specialty_doubletap_zombies", _ => "specialty_quickrevive_zombies" };
}
