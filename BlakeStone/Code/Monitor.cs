using System;

namespace BlakeStone;

internal sealed class Monitor
{
	readonly int[] legend = new int[6];
	internal readonly int[] Segments = new int[6];
	double scroll, pulse, score = -1;
	internal int Heart { get; private set; } = 2;
	internal int Score => (int)score;

	internal void Update( double delta, int health, int points )
	{
		scroll += delta * 70;
		while ( scroll >= 7 )
		{
			scroll -= 7;
			bool carry = false;
			for ( int i = 5; i >= 0; i-- )
			{
				if ( carry )
				{
					carry = false;
					legend[i] = legend[i + 1];
					Segments[i] = Segments[i + 1] - 4;
				}
				else if ( Segments[i] != 0 )
				{
					int n = ++Segments[i];
					carry = (legend[i], n) is (1, 5 ) or (2, 13 ) or (3, 22 or 27 );
					if ( (legend[i], n) is (1, > 8 ) or (2, > 17 ) or (3, > 27 ) ) legend[i] = Segments[i] = 0;
				}
			}
			if ( health <= 0 || legend[5] != 0 ) continue;
			if ( health < 33 ) (legend[5], Segments[5]) = (3, 18);
			else if ( health < 66 ) (legend[5], Segments[5]) = (2, 9);
			else if ( legend[4] != 1 ) (legend[5], Segments[5]) = (1, 1);
		}
		pulse += delta * 70;
		if ( health < 40 ) { Heart = health <= 0 ? 2 : 1; pulse = 0; }
		else if ( pulse >= 35 ) { Heart = Heart == 0 ? 2 : 0; pulse = 0; }
		if ( score < 0 || points < score ) score = points;
		double diff = points - score;
		if ( diff > 0 ) score = Math.Min( points, score + (diff > 1500 ? diff / 4 : delta * 70 * 8) );
	}
}
