using System;

namespace SourceEngine2.CounterStrike2;

// Source's shuffled Park-Miller stream, shared by the recoil and spread tables.
sealed class WeaponRandom
{
	readonly int[] table = new int[32];
	int state, last;

	internal void Reset( int seed )
	{
		state = (int)Math.Max( Math.Abs( (long)seed ) % int.MaxValue, 1 );
		for ( int i = 39; i >= 0; --i )
		{
			Advance();
			if ( i < table.Length ) table[i] = state;
		}
		last = table[0];
	}

	void Advance() => state = (int)(16807L * state % int.MaxValue);

	internal float Next()
	{
		Advance();
		int i = last >> 26;
		last = table[i];
		table[i] = state;
		return (float)(last / (double)int.MaxValue);
	}

	internal float Variation( float range ) => range * (2 * Next() - 1);
}
