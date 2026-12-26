using System;

namespace Descent;

// PHYSICS.C FT is one 64th of a second. Preserve the fractional interval
// between engine frames instead of rounding each frame to a DOS FrameTime.
internal struct MineClock
{
	internal const int Hz = 64;
	internal const int Frame = 65536 / Hz;
	internal const float Seconds = 1f / Hz;
	double _pending;
	internal float Fraction => (float)Math.Max( 0, _pending );
	internal int Advance( float seconds )
	{
		if ( !float.IsFinite( seconds ) || seconds <= 0 ) return 0;
		_pending += (double)seconds * Hz;
		int ticks = (int)Math.Floor( _pending + 1e-7 );
		_pending -= ticks;
		return ticks;
	}
}
