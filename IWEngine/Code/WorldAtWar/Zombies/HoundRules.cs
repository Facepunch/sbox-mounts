namespace IWEngine.WorldAtWar;

/// <summary>How the game's hellhound rounds go. Only its last two maps have them.</summary>
static class HoundRules
{
	/// <summary>How long the fog and the voice have before the first hound, and how long it stays quiet after the last.</summary>
	public const float Warning = 7, Aftermath = 8, FogStays = 2;
	/// <summary>How long lightning gathers before a hound comes out of it.</summary>
	public const float Strike = 1.5f, StepOut = 0.1f;
	/// <summary>How many there are at once for every player who's still standing.</summary>
	public const int AtOnce = 2;
	/// <summary>How many of them turn up among ordinary zombies at once.</summary>
	public const int MostStrays = 2;
	/// <summary>Half of them burn, and burst when they die.</summary>
	public const float Burning = 0.5f;

	/// <summary>The first round with hounds. Games that start later don't have to wait long either.</summary>
	public static int First( int round ) => round < 5 ? Game.Random.Int( 5, 7 ) : round + Game.Random.Int( 1, 2 );
	public static int Next( int round ) => round + Game.Random.Int( 4, 5 );

	/// <param name="time">1 for the first of these rounds, 2 for the second and so on.</param>
	public static int Count( int time, int players ) => Math.Max( 1, players ) * (time < 3 ? 6 : 8);

	public static float Health( string map, int time )
	{
		var steps = map == "shi_no_numa" ? new[] { 350f, 700, 1000, 1250 } : [400f, 900, 1300, 1600];
		return steps[Math.Clamp( time, 1, steps.Length ) - 1];
	}

	/// <summary>Seconds between one and the next, less so toward the end.</summary>
	/// <param name="share">How many of them have come.</param>
	public static float Delay( int time, float share ) => time switch { <= 1 => 3, 2 => 2.5f, 3 => 2, _ => 1.5f } - share;

	/// <summary>How far away from a player they appear.</summary>
	public static (float From, float To, float Level) Room( string map ) => map == "shi_no_numa" ? (200, 700, 100) : (400, 1000, float.MaxValue);

	/// <summary>Whether a hound comes instead of the next zombie, which only happens on the last map.</summary>
	/// <param name="strays">How many did in this round.</param>
	public static bool Strays( string map, int round, int strays )
	{
		if ( map != "der_riese" ) return false;
		var (chance, most) = round switch { > 30 => (0.03f, int.MaxValue), > 25 => (0.02f, 3), > 20 => (0.02f, 2), > 15 => (0.01f, 1), _ => (0f, 0) };
		return strays < most && Game.Random.Float() < chance;
	}
}
