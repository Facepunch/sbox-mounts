using System;

namespace BlakeStone;

internal readonly record struct AlienShot( int Page, int Frames, int Tics, int ImpactTics, int Sound )
{
	internal const float Speed = 90 * (7168 / 512);
	internal static AlienShot Get( string name ) => name switch
	{
		"scanshot" => new( 635, 3, 10, 8, 55 ),
		"podshot" or "lcanshot" => new( 647, 3, 10, 8, 55 ),
		"liquidshot" => new( 629, 3, 10, 8, -1 ),
		"spidermutantshot" => new( 737, 3, 6, 8, 55 ),
		"aciddragonshot" => new( 795, 3, 6, 8, 55 ),
		"electroshot" => new( 493, 2, 1, 6, 27 ),
		_ => throw new ArgumentException( name )
	};

	internal int Damage( int roll, bool baby ) => roll >> (Page == 493 ? 5 : 4) >> (baby ? 2 : 0);

	internal static bool Contact( float x, float y, float z ) =>
		Math.Abs( x ) < 72 && Math.Abs( y ) < 72 && Math.Abs( z ) < 64;
}

internal static class ShootMode
{
	internal static void Change( ref bool active, ref float ammo, int roll )
	{
		active = !active;
		ammo = active ? 1 + roll % 2 : 60 + roll % 60;
	}

	internal static bool Step( ref bool active, ref float ammo, float dt, Func<int> roll )
	{
		if ( ammo > dt * 70 ) ammo -= dt * 70;
		else
		{
			Change( ref active, ref ammo, roll() );
			if ( !active ) ammo = (int)ammo / 2;
		}
		return active;
	}
}
