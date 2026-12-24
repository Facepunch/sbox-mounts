namespace BlackOps2;

[Flags]
public enum Perk { None = 0, Juggernog = 1, DoubleTap = 2, SpeedCola = 4, StaminUp = 8, QuickRevive = 16, MuleKick = 32, Deadshot = 64, Flopper = 128, Tombstone = 256, WhosWho = 512, Cherry = 1024, Vulture = 2048 }

/// <summary>What perks do.</summary>
static class Perks
{
	public const float NormalHealth = 100, JuggernogHealth = 250;
	/// <summary>Double Tap II shortens the time between shots, and every bullet counts twice.</summary>
	public const float DoubleTapDelay = 0.75f;
	public const int DoubleTapBullets = 2;
	public const float SpeedColaReload = 0.5f;
	public const float StaminUpBreath = 2, StaminUpSpeed = 1.07f;

	/// <summary>Deadshot Daiquiri keeps guns steady, and turns whoever starts to aim close to a head to that head.</summary>
	public const float DeadshotSpread = 0.65f, DeadshotKick = 0.6f, DeadshotAngle = 7, DeadshotTime = 0.12f, DeadshotRange = 1800;

	/// <summary>Everyone can have this many at once.</summary>
	public const int Most = 4;

	public static Perk[] All => [Perk.Juggernog, Perk.DoubleTap, Perk.SpeedCola, Perk.StaminUp, Perk.QuickRevive, Perk.MuleKick, Perk.Deadshot, Perk.Flopper, Perk.Tombstone, Perk.WhosWho, Perk.Cherry, Perk.Vulture];

	/// <summary>The game's picture of it.</summary>
	public static string Icon( Perk perk ) => perk switch
	{
		Perk.Juggernog => "specialty_juggernaut_zombies",
		Perk.DoubleTap => "specialty_doubletap_zombies",
		Perk.SpeedCola => "specialty_fastreload_zombies",
		Perk.StaminUp => "specialty_marathon_zombies",
		Perk.MuleKick => "specialty_additionalprimaryweapon_zombies",
		Perk.Deadshot => "specialty_ads_zombies",
		Perk.Flopper => "specialty_divetonuke_zombies",
		Perk.Tombstone => "specialty_tombstone_zombies",
		Perk.WhosWho => "specialty_chugabud_zombies",
		Perk.Cherry => "specialty_electric_cherry_zombie",
		Perk.Vulture => "specialty_vulture_zombies",
		_ => "specialty_quickrevive_zombies"
	};
}
