using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed partial class Firearm
{
	[Property] public int SpreadSeed { get; set; }
	[Property] public bool Negev { get; set; }

	WeaponRandom spreadRandom;
	Vector2[] shotOffsets;

	Vector2[] ShotOffsets( int seed, int index, float inaccuracy, float spread )
	{
		int count = Ballistics.Pellets;
		if ( shotOffsets?.Length != count ) shotOffsets = new Vector2[count];
		var random = spreadRandom ??= new WeaponRandom();

		// Each pellet rolls its own aim error first. The radius and angle draws
		// are reversed for the weapon spread that follows.
		random.Reset( seed + 1 );
		for ( int i = 0; i < count; i++ )
		{
			var radius = Radius( random.Next(), index );
			shotOffsets[i] = Direction( random.Next() ) * (radius * inaccuracy);
		}

		if ( SpreadSeed != 0 )
		{
			// Shotguns use one ring per pellet and a different pattern per shot.
			random.Reset( SpreadSeed );
			for ( int i = 0; i < index * count * 2; i++ ) random.Next();
		}

		for ( int i = 0; i < count; i++ )
		{
			var direction = Direction( random.Next() );
			var radius = SpreadSeed != 0 ? (i + random.Next()) / count : Radius( random.Next(), index );
			shotOffsets[i] += direction * (radius * spread);
		}
		return shotOffsets;
	}

	float Radius( float radius, int index )
	{
		if ( Fanning ) return 1 - radius * radius;
		if ( !Negev || index >= 3 ) return radius;
		for ( int i = index; i < 3; i++ ) radius *= radius;
		return 1 - radius;
	}

	static Vector2 Direction( float turns )
	{
		var (sin, cos) = MathF.SinCos( turns * MathF.Tau );
		return new Vector2( cos, sin );
	}
}
