using System;

namespace Descent;

// MISSION.C built-in mission, GAMESEQ.C AdvanceLevel and DoEndLevelScoreGlitz.
// Keep score components separate so the end screen needs no duplicate rules.
public readonly record struct MineBonus( int Shield, int Energy, int Hostage, int Skill, int FullRescue, int Ships )
{
	public int Total => Shield + Energy + Hostage + Skill + FullRescue + Ships;

	internal static MineBonus Calculate( int level, int difficulty, int points, float shields, float energy,
		int rescued, int totalHostages, int lives, bool multiplayer, bool cheats )
	{
		if ( cheats ) return default;
		int factor = difficulty + 1;
		int skill = difficulty > 1 ? points * (difficulty - 1) / 2 : 0;
		return new( (int)MathF.Floor( shields ) * 10 * factor, (int)MathF.Floor( energy ) * 5 * factor,
			rescued * 500 * factor, skill - skill % 100, rescued == totalHostages ? rescued * 1000 * factor : 0,
			level == 27 && !multiplayer ? lives * 10000 : 0 );
	}
}

public readonly record struct MineResult( int Level, int NextLevel, bool Secret, bool Died, int Lives,
	int Rescued, int Points, MineBonus Bonus )
{
	public int Total => Points + Bonus.Total;
	public bool GameOver => Lives == 0;
	public bool CampaignComplete => Level == 27 && !GameOver;

	internal static int Destination( int level, bool secret )
	{
		if ( secret ) return level switch
		{
			10 => -1,
			21 => -2,
			24 => -3,
			_ => throw new ArgumentOutOfRangeException( nameof( level ) )
		};
		return level switch
		{
			-1 => 11,
			-2 => 22,
			-3 => 25,
			27 => 0,
			>= 1 and < 27 => level + 1,
			_ => throw new ArgumentOutOfRangeException( nameof( level ) )
		};
	}

	internal static MineResult Resolve( int level, bool secret, bool died, int difficulty, int points, int startingScore,
		float shields, float energy, int rescued, int totalHostages, int lives, bool multiplayer = false, bool cheats = false )
	{
		if ( died )
		{
			if ( !multiplayer ) lives--;
			rescued = 0;
			energy = shields = 0;
			secret = false;
		}
		if ( lives <= 0 ) return new( level, 0, false, true, 0, 0, points, default );
		var bonus = MineBonus.Calculate( level, difficulty, points, shields, energy, rescued, totalHostages, lives, multiplayer, cheats );
		// GAUGES.C add_bonus_points_to_score can cross several life thresholds.
		if ( !multiplayer ) lives += (startingScore + points + bonus.Total) / 50000 - (startingScore + points) / 50000;
		return new( level, Destination( level, secret ), secret, died, lives, rescued, points, bonus );
	}
}
