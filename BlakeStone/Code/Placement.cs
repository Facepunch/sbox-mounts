using System.Collections.Generic;

namespace BlakeStone;

internal enum StaticKind { None, Block, Dressing, Bonus }

internal readonly record struct Placement( int X, int Y, int Index, StaticKind Kind, int Page )
{
	// BSTONE_StaticInfo, relative sprite pages. The gaps are deliberate.
	internal static (StaticKind Kind, int Page) Lookup( int index ) => index switch
	{
		0 => (StaticKind.Bonus, 1),
		1 => (StaticKind.Block, 2),
		2 => (StaticKind.Block, 3),
		3 => (StaticKind.Block, 4),
		4 => (StaticKind.Block, 5),
		5 => (StaticKind.Block, 6),
		6 => (StaticKind.Dressing, 7),
		7 => (StaticKind.Dressing, 8),
		8 => (StaticKind.Block, 9),
		9 => (StaticKind.Dressing, 10),
		10 => (StaticKind.Block, 11),
		11 => (StaticKind.Block, 12),
		12 => (StaticKind.Block, 13),
		13 => (StaticKind.Block, 14),
		14 => (StaticKind.Dressing, 15),
		15 => (StaticKind.Block, 16),
		16 => (StaticKind.Block, 17),
		17 => (StaticKind.Dressing, 18),
		18 => (StaticKind.Block, 19),
		19 => (StaticKind.Block, 20),
		20 => (StaticKind.Dressing, 21),
		21 => (StaticKind.Dressing, 22),
		22 => (StaticKind.Dressing, 23),
		23 => (StaticKind.Block, 24),
		24 => (StaticKind.Bonus, 25),
		25 => (StaticKind.Block, 26),
		26 => (StaticKind.Bonus, 27),
		27 => (StaticKind.Bonus, 28),
		28 => (StaticKind.Bonus, 29),
		29 => (StaticKind.Bonus, 30),
		31 => (StaticKind.Bonus, 32),
		32 => (StaticKind.Bonus, 33),
		33 => (StaticKind.Bonus, 34),
		34 => (StaticKind.Bonus, 35),
		35 => (StaticKind.Bonus, 36),
		36 => (StaticKind.Bonus, 37),
		37 => (StaticKind.Block, 38),
		38 => (StaticKind.Block, 39),
		39 => (StaticKind.Block, 40),
		40 => (StaticKind.Bonus, 41),
		41 => (StaticKind.Dressing, 42),
		42 => (StaticKind.Bonus, 43),
		43 => (StaticKind.Dressing, 44),
		44 => (StaticKind.Bonus, 45),
		45 => (StaticKind.Dressing, 46),
		46 => (StaticKind.Bonus, 47),
		47 => (StaticKind.Dressing, 48),
		49 => (StaticKind.Block, 595),
		50 => (StaticKind.Block, 553),
		51 => (StaticKind.Block, 574),
		52 => (StaticKind.Block, 599),
		53 => (StaticKind.Block, 557),
		54 => (StaticKind.Block, 578),
		55 => (StaticKind.Dressing, 305),
		60 => (StaticKind.Dressing, 96),
		61 => (StaticKind.Dressing, 101),
		62 => (StaticKind.Bonus, 49),
		63 => (StaticKind.Bonus, 50),
		64 => (StaticKind.Bonus, 51),
		65 => (StaticKind.Bonus, 52),
		66 => (StaticKind.Block, 53),
		67 => (StaticKind.Block, 54),
		68 => (StaticKind.Block, 55),
		69 => (StaticKind.Dressing, 56),
		70 => (StaticKind.Dressing, 57),
		71 => (StaticKind.Dressing, 61),
		72 => (StaticKind.Dressing, 62),
		73 => (StaticKind.Block, 63),
		75 => (StaticKind.Bonus, 716),
		76 => (StaticKind.Bonus, 718),
		77 => (StaticKind.Block, 58),
		78 => (StaticKind.Block, 59),
		79 => (StaticKind.Block, 60),
		80 => (StaticKind.Block, 65),
		81 => (StaticKind.Block, 66),
		82 => (StaticKind.Block, 67),
		83 => (StaticKind.Dressing, 68),
		84 => (StaticKind.Bonus, 69),
		85 => (StaticKind.Bonus, 70),
		86 => (StaticKind.Bonus, 71),
		87 => (StaticKind.Block, 72),
		88 => (StaticKind.Block, 73),
		89 => (StaticKind.Block, 74),
		90 => (StaticKind.Block, 75),
		91 => (StaticKind.Block, 76),
		92 => (StaticKind.Dressing, 77),
		93 => (StaticKind.Dressing, 78),
		94 => (StaticKind.Dressing, 79),
		95 => (StaticKind.Dressing, 80),
		96 => (StaticKind.Dressing, 151),
		97 => (StaticKind.Dressing, 201),
		98 => (StaticKind.Dressing, 251),
		99 => (StaticKind.Dressing, 400),
		100 => (StaticKind.Dressing, 440),
		101 => (StaticKind.Dressing, 528),
		102 => (StaticKind.Dressing, 544),
		103 => (StaticKind.Dressing, 565),
		104 => (StaticKind.Dressing, 586),
		105 => (StaticKind.Dressing, 607),
		106 => (StaticKind.Dressing, 667),
		107 => (StaticKind.Dressing, 475),
		108 => (StaticKind.Bonus, 81),
		109 => (StaticKind.Bonus, 82),
		_ => default
	};

	internal static IEnumerable<Placement> Scan( Level level, int skill )
	{
		return Scan( level, skill, new MapParameters( level ) );
	}

	internal static IEnumerable<Placement> Scan( Level level, int skill, MapParameters metadata, bool fallbackOnly = false )
	{
		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
			{
				int i = y * 64 + 63 - x;
				if ( metadata.Consumed( i ) ) continue;
				int value = level.Entities[i];
				if ( fallbackOnly && value is >= 23 and <= 88 or >= 381 and <= 424 ) continue;
				if ( value is >= 55 and <= 59 && level.Geometry[i] is >= 88 and <= 105 ) continue;
				int index = value switch
				{
					>= 23 and <= 88 => value - 23,
					>= 381 and <= 424 => value - 315,
					135 when skill < 2 => 51,
					136 when skill < 3 => 51,
					171 when skill < 2 => 50,
					172 when skill < 3 => 50,
					173 when skill < 2 => 49,
					161 when skill < 3 => 49,
					_ => -1
				};
				var (kind, page) = Lookup( index );
				if ( kind != StaticKind.None ) yield return new( x, y, index, kind, page );
			}
	}
}
