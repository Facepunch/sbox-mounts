using System;

namespace BlakeStone;

// One player's source counters. Map clearance is shared separately.
internal sealed class Supplies
{
	internal int SentTokens = -1;
	internal int Charge = 8, Tokens, Score, LifeScore, Lives = 3, NextExtra = 400000;
	internal (int X, int Y) Previous = (-1, -1);
	internal ulong Reached { get; set; }
	internal MessageGate Messages = default;

	internal static int Card( string color ) => color switch
	{
		"red" => 1,
		"yellow" => 2,
		"green" => 4,
		"blue" => 8,
		"gold" => 16,
		_ => 0
	};

	internal (int Sound, string Text) Purchase( bool food, ref int stock, ref int health )
	{
		if ( stock <= 0 ) return (6, "\r\r   FOOD UNIT MACHINE\r    IS OUT OF ORDER.^XX");
		if ( health >= 100 ) return (6, "\r\r    CAN'T EAT NOW,\r     NOT HUNGRY.");
		if ( Tokens < 1 ) return (6, "\r\r  YOU DON'T HAVE ANY\r     FOOD TOKENS!");
		Tokens--;
		stock--;
		health = Math.Min( 100, health + (food ? 10 : 7) );
		return (10, food ? "\r FOOD UNIT DISPENSES\r SOMETHING RESEMBLING\r        FOOD."
			: "\r\r FOOD UNIT DISPENSES\r  A COLD BEVERAGE.");
	}

	internal static int Weapon( int item ) => item switch { 24 => 1, 27 => 2, 28 => 3, 46 => 4, _ => -1 };

	// Returns the source AdLib ordinal, or -1 when the item remains in the world.
	internal int Collect( int item, ref int health, ref int cards, int roll )
	{
		if ( Weapon( item ) >= 0 )
		{
			Charge = Math.Min( 100, Charge + 6 );
			return item switch { 24 => 2, 27 => 30, 28 => 38, _ => 60 };
		}
		if ( item is >= 32 and <= 36 )
		{
			int bit = 1 << (item - 32);
			if ( (cards & bit) != 0 ) return -1;
			cards |= bit;
			return 12;
		}
		if ( item is 108 or 109 )
		{
			if ( Tokens >= 25 ) return -1;
			Tokens = Math.Min( 25, Tokens + (item == 108 ? 1 : 5) );
			return 96;
		}
		if ( item is 26 or 31 )
		{
			if ( Charge >= 100 ) return -1;
			Charge = Math.Min( 100, Charge + (item == 26 ? 8 : 1 + roll) );
			return 31;
		}
		int heal = item switch
		{
			0 when health <= 15 => 5,
			29 => 30,
			40 => 5,
			42 => 15,
			44 => 20,
			75 => 8,
			76 => 10,
			_ => 0
		};
		if ( heal > 0 && health < 100 )
		{
			health = Math.Min( 100, health + heal );
			return 33;
		}
		int points = Points( item );
		if ( points == 0 ) return -1;
		Award( points );
		return item switch { 62 => 35, 63 => 36, 65 => 45, _ => 37 };
	}

	internal static int Points( int item ) => item switch
	{
		62 => 100,
		63 => 500,
		64 => 1000,
		65 => 5000,
		84 => 750,
		85 => 500,
		86 => 250,
		_ => 0
	};

	internal bool HeldUse { get; set; }
	internal double AskAgain { get; set; }

	internal void EndLife( bool multiplayer )
	{
		if ( !multiplayer ) LifeScore = 0;
	}

	internal void Award( int points, bool alive = true )
	{
		Score += points;
		if ( alive ) LifeScore += points;
		if ( Score >= NextExtra )
		{
			NextExtra += 400000;
			Lives = Math.Min( 4, Lives + 1 );
		}
	}
}
