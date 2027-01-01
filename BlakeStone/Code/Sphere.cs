using System;

namespace BlakeStone;

// sv_wolf3d_bstone_electrosphere.BStoneSphereStep, in local tile coordinates.
internal sealed class Sphere
{
	static readonly (int X, int Y)[] Vertical = [(0, 1), (0, -1)];
	static readonly (int X, int Y)[] Horizontal = [(1, 0), (-1, 0)];
	static readonly (int X, int Y)[] Diagonal = [(1, 1), (1, -1), (-1, 1), (-1, -1)];
	readonly (int X, int Y)[] directions;
	readonly Func<int, int, bool> wall;
	readonly Func<int, int> choose;
	internal double X, Y;
	int dx, dy;
	double carry, nextSound;

	internal Sphere( string kind, double x, double y, Func<int, int, bool> blocked, Func<int, int> pick )
	{
		directions = kind switch
		{
			"electrosphere_v" => Vertical,
			"electrosphere_h" => Horizontal,
			"electrosphere_d" => Diagonal,
			_ => throw new ArgumentException( kind )
		};
		X = x;
		Y = y;
		wall = blocked;
		choose = pick;
		(dx, dy) = directions[choose( directions.Length )];
	}

	internal readonly record struct Snapshot( double X, double Y, int Dx, int Dy, double Carry, double Sound );
	internal Snapshot Save( double now ) => new( X, Y, dx, dy, carry, nextSound - now );
	internal Sphere( string kind, Snapshot state, double now, Func<int, int, bool> blocked, Func<int, int> pick )
		: this( kind, state.X, state.Y, blocked, static _ => 0 )
	{
		choose = pick;
		dx = state.Dx;
		dy = state.Dy;
		carry = state.Carry;
		nextSound = state.Sound + now;
	}

	internal int Step( double dt, bool baby )
	{
		double tics = dt * 70, move = 3096d / 65536 * tics;
		bool Blocked( int a, int b ) => wall( (int)Math.Floor( X + a * move ), (int)Math.Floor( Y + b * move ) );
		if ( !Blocked( dx, dy ) )
		{
			X += dx * move;
			Y += dy * move;
		}
		else if ( !Blocked( -dx, -dy ) ) (dx, dy) = (-dx, -dy);
		else
		{
			Span<int> options = stackalloc int[4];
			int count = 0;
			for ( int i = 0; i < directions.Length; ++i )
				if ( !Blocked( directions[i].X, directions[i].Y ) ) options[count++] = i;
			if ( count > 0 ) (dx, dy) = directions[options[choose( count )]];
		}
		carry += (baby ? 1 : 4) * tics;
		int damage = (int)carry;
		carry -= damage;
		return damage;
	}

	internal bool Touches( double x, double y ) => Math.Max( Math.Abs( X - x ), Math.Abs( Y - y ) ) < 1;

	internal bool Zap( double now )
	{
		if ( now < nextSound ) return false;
		nextSound = now + .4;
		return true;
	}
}
