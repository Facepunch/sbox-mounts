using System;

namespace BlakeStone;

// SourceCheckLine works in mirrored source coordinates with eight fractional bits.
internal static class Sight
{
	internal static bool Clear( Level map, double x, double y, double endX, double endY, Func<int, int, double?> door )
	{
		if ( x < 0 || y < 0 || endX < 0 || endY < 0 || x >= 64 || y >= 64 || endX >= 64 || endY >= 64 ) return false;
		int x1 = (int)((64 - x) * 256), y1 = (int)(y * 256);
		int x2 = (int)((64 - endX) * 256), y2 = (int)(endY * 256);
		return Pass( x1, y1, x2, y2, false ) && Pass( y1, x1, y2, x2, true );

		bool Pass( int a1, int b1, int a2, int b2, bool swap )
		{
			int t1 = a1 >> 8, t2 = a2 >> 8;
			if ( t1 == t2 ) return true;
			int step = t2 > t1 ? 1 : -1;
			int partial = step == 1 ? 256 - a1 % 256 : a1 % 256;
			int slope = Math.Clamp( (b2 - b1) * 256 / Math.Abs( a2 - a1 ), -32767, 32767 );
			int frac = b1 + ((slope * partial) >> 8);
			for ( int cell = t1 + step; cell != t2 + step; cell += step )
			{
				int other = frac >> 8;
				frac += slope;
				int px = 63 - (swap ? other : cell), py = swap ? cell : other;
				if ( (uint)px >= 64 || (uint)py >= 64 ) return false;
				int tile = Level.GetCell( map.Geometry, px, py ).Value;
				if ( tile is >= 88 and <= 105 && door( px, py ) is double fraction )
				{
					int intercept = (int)(frac - slope / 2d) & 65535;
					if ( intercept > (int)(fraction * 65536) ) return false;
				}
				else if ( tile is >= 1 and <= 105 ) return false;
			}
			return true;
		}
	}
}
