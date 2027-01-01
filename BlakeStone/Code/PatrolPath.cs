using System;
using static BlakeStone.Floor;

namespace BlakeStone;

// Direction indices follow PATROL_DIR_VECTORS in mirrored map space.
internal sealed class PatrolPath
{
	static readonly (int X, int Y)[] Directions =
		[(1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1), (1, 1)];
	int heading, turn;
	bool target;
	internal float X, Y;
	internal int Heading => heading;

	internal PatrolPath( float yaw ) => heading = (int)Math.Round( -yaw / 45 ) & 7;

	void Aim( int x, int y )
	{
		X = (x + .5f) * Tile;
		Y = (y + .5f) * Tile;
		target = true;
	}

	internal void Select( int x, int y, float px, float py, int arrow )
	{
		if ( target && (X - px) * (X - px) + (Y - py) * (Y - py) > .01f ) return;
		Aim( x, y );
		if ( (X - px) * (X - px) + (Y - py) * (Y - py) > 1 ) return;
		if ( arrow is >= 90 and <= 97 ) heading = arrow - 90;
		Aim( x + Directions[heading].X, y + Directions[heading].Y );
	}

	// After a failed sweep Lua rotates the direction of travel. A blocked
	// destination tile is rejected earlier, using the saved patrol heading.
	internal void SweepBlocked( float px, float py )
	{
		float best = float.NegativeInfinity;
		for ( int i = 0; i < Directions.Length; ++i )
		{
			var (dx, dy) = Directions[i];
			float dot = (X - px) * dx + (Y - py) * dy;
			if ( dx != 0 && dy != 0 ) dot *= .70710678f;
			if ( dot > best ) { best = dot; heading = i; }
		}
	}

	internal int Blocked( int x, int y, Func<bool> clockwise )
	{
		if ( turn == 0 ) turn = clockwise() ? -1 : 1;
		heading = (heading + turn) & 7;
		Aim( x + Directions[heading].X, y + Directions[heading].Y );
		return (8 - heading) * 45 % 360;
	}

	internal (float X, float Y) Advance( float px, float py, float travel )
	{
		float dx = X - px, dy = Y - py;
		float axis = MathF.Max( MathF.Abs( dx ), MathF.Abs( dy ) );
		if ( axis <= travel ) return (X, Y);
		return (px + travel * dx / axis, py + travel * dy / axis);
	}

	internal void ClearTarget() => target = false;
	internal void Moved() => turn = 0;
}
