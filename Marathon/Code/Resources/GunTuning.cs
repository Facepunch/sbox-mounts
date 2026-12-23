namespace Marathon;

/// <summary>How a gun decides when a shot leaves it.</summary>
internal enum FireMode
{
	Normal,
	/// <summary>Holding charges it; releasing at full charge fires. Letting go early fires nothing.</summary>
	Charge,
	/// <summary>Like Charge, but the charge has levels and one is enough to fire.</summary>
	Levels,
	/// <summary>A tap fires a normal shot; holding builds a stronger one.</summary>
	TapOrCharge,
	/// <summary>Charges by itself while the scope is up; it can always fire.</summary>
	Scoped,
}

/// <summary>
/// What the game's own tuning record says about each gun: the tables in its entity's 80803F8E
/// list, which hold a row for every tenth of a stat (docs/weapon-tuning.md). A gun with no
/// upgrades sits on the row for 10.
/// </summary>
internal sealed record GunTuning
{
	/// <summary>Degrees the view is thrown per shot: right (min, max) and down (min, max). Table 19.</summary>
	internal readonly record struct Kick( float YawMin, float YawMax, float PitchMin, float PitchMax );

	public FireMode Mode { get; init; }
	/// <summary>Seconds to a full charge, or to the first level. Table 11.</summary>
	public float Charge { get; init; }
	/// <summary>Seconds for each level after the first.</summary>
	public float LevelTime { get; init; }
	public int Levels { get; init; } = 1;
	/// <summary>Damage added at full charge, or by each level after the first. The mount's own figure: not found in the game or published.</summary>
	public float ChargeDamage { get; init; }
	/// <summary>Spread at the highest level, against the lowest.</summary>
	public float ChargeSpread { get; init; } = 1;
	/// <summary>Rounds' worth of battery a charged shot drains. Table 1.</summary>
	public int ChargeRounds { get; init; } = 1;

	/// <summary>Shots a second at rest and after firing for RampTime. 0 for a steady gun. Table 0.</summary>
	public float StartRate { get; init; }
	public float EndRate { get; init; }
	public float RampTime { get; init; } = 1;
	public float RampBack { get; init; } = 1;

	/// <summary>Shots until the gun locks up and has to cool. 0 if it never does.</summary>
	public int OverheatShots { get; init; }
	/// <summary>Its projectiles steer to a target within this many degrees of the sight (the published aim assist cone).</summary>
	public float Tracking { get; init; }
	/// <summary>Volt batteries win charge back while the gun isn't fired, unless they ran dry.</summary>
	public bool Battery { get; init; }

	static readonly GunTuning Plain = new();

	public static GunTuning For( string name ) => name is null ? Plain : Special.GetValueOrDefault( name ) ?? Plain;

	public static Kick KickOf( string name ) => name is not null && Kicks.TryGetValue( name, out var k ) ? k : new( 0.3f, 0.4f, -0.7f, -1f );

	static readonly Dictionary<string, GunTuning> Special = new()
	{
		["V00 Zeus RG"] = new() { Mode = FireMode.Charge, Charge = 1f },
		["Ares RG"] = new() { Mode = FireMode.Charge, Charge = 1.2f },
		["V85 Circuit Breaker"] = new() { Mode = FireMode.Levels, Charge = 1f, LevelTime = 0.325f, Levels = 3, ChargeDamage = 0.25f, ChargeSpread = 1.5f },
		["V85 Free-Tail"] = new() { Mode = FireMode.Levels, Charge = 1f, LevelTime = 0.325f, Levels = 4, ChargeDamage = 0.25f, ChargeSpread = 1.75f },
		["V11 Punch"] = new() { Mode = FireMode.TapOrCharge, Charge = 1.7f, ChargeDamage = 2f, ChargeRounds = 5, OverheatShots = 12, Battery = true },
		// The V66's and V99's charge times are the length of the game's own charge-up sounds.
		["V66 Lookout"] = new() { Mode = FireMode.TapOrCharge, Charge = 0.83f, ChargeDamage = 1f, ChargeRounds = 5, Battery = true },
		["V99 Channel Rifle"] = new() { Mode = FireMode.Scoped, Charge = 1f, LevelTime = 1f, Levels = 2, ChargeDamage = 0.25f },
		["V99 Watchtower"] = new() { Mode = FireMode.Scoped, Charge = 0.8f, LevelTime = 0.8f, Levels = 2, ChargeDamage = 0.25f },
		["V75 Scar"] = new() { StartRate = 7f, EndRate = 2f, RampTime = 1f, RampBack = 1f, Tracking = 2.88f, Battery = true },
		["V22 Volt Thrower"] = new() { StartRate = 9f, EndRate = 2.333f, RampTime = 1f, RampBack = 0.5f, Tracking = 1.78f, Battery = true },
		["Conquest LMG"] = new() { StartRate = 3.5f, EndRate = 9f, RampTime = 0.45f, RampBack = 0.2f },
	};

	/// <summary>
	/// How much longer a reload from empty takes than one with rounds left, which is the published
	/// figure: the two columns of table 10. Guns that aren't listed take the same for both.
	/// </summary>
	public static float EmptyReload( string name ) => name is null ? 1 : EmptyReloads.GetValueOrDefault( name, 1f );

	static readonly Dictionary<string, float> EmptyReloads = new()
	{
		["BR33 Volley Rifle"] = 3.7f / 3f,
		["BRRT SMG"] = 4.042f / 3.72f,
		["DRRVISH"] = 4.042f / 3.72f,
		["Bully SMG"] = 3.237f / 2.759f,
		["CE Tactical Sidearm"] = 2.34f / 1.8f,
		["Conquest LMG"] = 6.903f / 6.398f,
		["Copperhead RF"] = 3.4f / 2.366f,
		["D54 Battle Pistol"] = 3.017f / 2.686f,
		["Demolition HMG"] = 6.2f / 5.458f,
		["Hardline PR"] = 3.761f / 3.596f,
		["Impact HAR"] = 3.509f / 2.926f,
		["KKV-9SD"] = 3.48f / 3.156f,
		["Longshot"] = 4.662f / 3.348f,
		["M77 Assault Rifle"] = 3.636f / 2.604f,
		["M77 Omnipositor"] = 3.636f / 2.604f,
		["Magnum MC"] = 2.269f / 1.897f,
		["Outland"] = 4.333f / 3.6f,
		["Overrun AR"] = 3.4f / 2.366f,
		["Retaliator LMG"] = 6.861f / 6.029f,
		["Salt Wages"] = 6.861f / 6.029f,
		["Stryder M1T"] = 3.9f / 3.423f,
		["Twin Tap HBR"] = 3.4f / 2.366f,
		["WSTR Combat Shotgun"] = 2.686f / 2.645f,
	};

	static readonly Dictionary<string, Kick> Kicks = new()
	{
		["Ares RG"] = new( 0.15f, 0.45f, -1f, -1f ),
		["BR33 Volley Rifle"] = new( 0.5f, 0.9f, -0.5f, -0.5f ),
		["BRRT SMG"] = new( 0.75f, 2.5f, -0.4f, -1.2f ),
		["Biotoxic Disinjector"] = new( 0.3f, 0.4f, -0.7f, -1f ),
		["Bully SMG"] = new( 0.45f, 0.75f, -0.3f, -0.3f ),
		["CE Tactical Sidearm"] = new( 0.5f, 1.5f, -1f, -1f ),
		["Conquest LMG"] = new( 0f, 0f, -0.4f, -0.4f ),
		["Copperhead RF"] = new( 0.25f, 0.5f, -0.5f, -0.5f ),
		["D54 Battle Pistol"] = new( 0.5f, 1.5f, -1f, -1f ),
		["Demolition HMG"] = new( -0.5f, -0.7f, -0.7f, -1f ),
		["Hardline PR"] = new( 0.5f, 0.9f, -0.5f, -0.5f ),
		["Impact HAR"] = new( 0.5f, 1.5f, -0.5f, -0.5f ),
		["KKV-9SD"] = new( 0.3f, 0.4f, -0.7f, -1f ),
		["Longshot"] = new( 1f, 1.5f, -1f, -2.5f ),
		["M77 Assault Rifle"] = new( 0.3f, 0.4f, -0.7f, -1f ),
		["Magnum MC"] = new( 0f, 0f, -1f, -1.5f ),
		["Misriah 2442"] = new( 0.1f, 0.4f, -0.45f, -0.475f ),
		["Outland"] = new( 1f, 1.5f, -1f, -1.5f ),
		["Overrun AR"] = new( 0.3f, 0.4f, -0.7f, -1f ),
		["Repeater HPR"] = new( 0.5f, 1.5f, -0.5f, -0.5f ),
		["Retaliator LMG"] = new( 0.5f, 0.9f, -0.5f, -0.5f ),
		["Stryder M1T"] = new( -0.05f, 0.01f, -0.4f, -1f ),
		["Twin Tap HBR"] = new( 0.5f, 1.5f, -0.5f, -0.5f ),
		["V00 Zeus RG"] = new( 0f, 0f, -0.3f, -0.4f ),
		["V11 Punch"] = new( 0f, 0f, 0f, 0f ),
		["V22 Volt Thrower"] = new( 0.8f, 2.8f, -0.5f, -1.2f ),
		["V66 Lookout"] = new( 0.5f, 1.5f, -0.5f, -0.5f ),
		["V75 Scar"] = new( 0.5f, 1.5f, -0.5f, -0.5f ),
		["V85 Circuit Breaker"] = new( 0.05f, 0.09f, -0.45f, -0.475f ),
		["V99 Channel Rifle"] = new( 1f, 1.5f, -1f, -2.5f ),
		["WSTR Combat Shotgun"] = new( 0.1f, 0.4f, -0.45f, -0.475f ),
		["DRRVISH"] = new( 0.75f, 2.5f, -0.4f, -1.2f ),
		["M77 Omnipositor"] = new( 0.3f, 0.4f, -0.7f, -1f ),
		["Salt Wages"] = new( 0.5f, 0.9f, -0.5f, -0.5f ),
		["V85 Free-Tail"] = new( 0.05f, 0.09f, -0.45f, -0.475f ),
		["V99 Watchtower"] = new( 1f, 1.5f, -1f, -2.5f ),
	};
}
