namespace Marathon;

/// <summary>
/// How a gun's rounds fly, from the game's own projectile objects (docs/weapon-tuning.md). Guns that aren't
/// listed hit at once: the game gives their rounds a speed of 9999.
/// </summary>
/// <param name="Speed">Metres a second.</param>
/// <param name="Gravity">Share of normal gravity.</param>
/// <param name="Range">Metres until a round is gone.</param>
/// <param name="Glow">Colour of the light it gives off, from its shader.</param>
internal sealed record GunFlight( float Speed, float Gravity, float Range, Color Glow )
{
	static readonly Color Bullet = new( 0.905f, 0.130f, 0.0012f ), Pellet = new( 1, 0.198f, 0.063f ), Volt = new( 0, 0.351f, 1 ), Lookout = new( 0, 1, 0.556f );

	/// <summary>The Disinjector's yellow-green.</summary>
	public static readonly Color Gel = new( 0.328f, 1, 0.0758f );

	public static GunFlight For( string name ) => name is null ? null : All.GetValueOrDefault( name );

	static readonly Dictionary<string, GunFlight> All = new()
	{
		["Longshot"] = new( 800, 0.9f, 5000, Bullet ),
		["Outland"] = new( 800, 0.9f, 5000, Bullet ),
		["Hardline PR"] = new( 880, 0, 5000, Bullet ),
		["Repeater HPR"] = new( 880, 0, 5000, Bullet ),
		["Stryder M1T"] = new( 730, 0, 5000, Bullet ),
		["Conquest LMG"] = new( 550, 0.4f, 5000, Bullet ),
		["Misriah 2442"] = new( 350, 1.3f, 50, Pellet ),
		["WSTR Combat Shotgun"] = new( 350, 1.3f, 50, Pellet ),
		["V22 Volt Thrower"] = new( 78, 0, 200, Volt ),
		["V75 Scar"] = new( 400, 0, 120, Volt ),
		["V11 Punch"] = new( 500, 0, 60, Volt ),
		["V66 Lookout"] = new( 730, 0, 5000, Lookout ),
	};
}

/// <summary>The Biotoxic Disinjector: a beam of gel, and a grenade on the other button.</summary>
internal static class Disinjector
{
	public const string Name = "Biotoxic Disinjector";

	/// <summary>
	/// The game's own: the grenade's speed (m/s) and share of gravity, the beam's reach (m). The delay is the second
	/// figure in the gun's fire-rate table, taken to be the grenade's.
	/// </summary>
	public const float GrenadeSpeed = 34, GrenadeGravity = 0.85f, BeamRange = 77, GrenadeDelay = 1;

	/// <summary>The mount's own figures: neither the files nor anything published gives them. The cost is in rounds of the 40.</summary>
	public const float GrenadeDamage = 120, GrenadeRadius = 4, GrenadeFuse = 1.3f;
	public const int GrenadeCost = 2;

	/// <summary>Sounds from the beam's, the grenade's and the burst's own records. What each is for is the mount's reading.</summary>
	public const uint BeamStart = 0x80A6B8E5, BeamLoop = 0x80A6B8D5, BeamEnd = 0x80A6B937, Launch = 0x80A6B881, Bounce = 0x80A6BA0E, Burst = 0x80A6BCDC;

	public static readonly GunFlight Grenade = new( GrenadeSpeed, GrenadeGravity, 3000, GunFlight.Gel );
}
