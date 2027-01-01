namespace IWEngine.WorldAtWar;

/// <summary>How the game makes every round harder than the one before.</summary>
static class RoundRules
{
	const float FirstHealth = 150, HealthPerRound = 100, HealthGrowth = 1.1f;
	/// <summary>The last round in which health goes up by a fixed amount.</summary>
	const int LastSteadyRound = 9;
	/// <summary>Where health stops growing, so that it stays a number that counts.</summary>
	const float MostHealth = 1e9f;

	/// <summary>How many zombies walk around at once.</summary>
	public const int MostAlive = 24;
	const int PerPlayer = 6;

	const float FirstDelay = 2, DelayGrowth = 0.95f, LeastDelay = 0.08f;
	const int PacePerRound = 8, PaceRange = 35;
	/// <summary>From this round on the last zombie runs for it.</summary>
	const int LastOneSprints = 4;

	public static float Health( int round )
	{
		float health = FirstHealth + HealthPerRound * (Math.Clamp( round, 1, LastSteadyRound ) - 1);
		return MathF.Min( MostHealth, health * MathF.Pow( HealthGrowth, Math.Max( 0, round - LastSteadyRound ) ) );
	}

	/// <summary>How many zombies a round has.</summary>
	public static int Count( int round, int players )
	{
		float growth = MathF.Max( 1, round / 5f );
		if ( round >= 10 ) growth *= round * 0.15f;
		int count = MostAlive + (int)((players <= 1 ? 0.5f : players - 1) * PerPlayer * growth);
		float share = round switch { <= 1 => 0.2f, 2 => 0.4f, 3 => 0.6f, 4 => 0.8f, _ => 1 };
		return Math.Max( 1, (int)(count * share) );
	}

	/// <summary>Seconds between one zombie and the next.</summary>
	public static float SpawnDelay( int round ) => MathF.Max( LeastDelay, FirstDelay * MathF.Pow( DelayGrowth, round - 1 ) );

	/// <summary>Whether a new zombie walks, runs or sprints: 0, 1 or 2.</summary>
	public static int Pace( int round )
	{
		int start = round <= 1 ? 1 : round * PacePerRound;
		return Game.Random.Int( start, start + PaceRange - 1 ) switch { <= 35 => 0, <= 70 => 1, _ => 2 };
	}

	public static bool LastSprints( int round ) => round >= LastOneSprints;
}
