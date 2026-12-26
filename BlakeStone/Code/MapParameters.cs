using System;
using System.Collections.Generic;

namespace BlakeStone;

// Packed words follow source order. Positive entries hold FAxx + 1 so FA00 is distinct from no parameter.
internal sealed class MapParameters
{
	readonly short[] values = new short[4096];
	internal bool Consumed( int index ) => values[index] < 0;
	internal int Parameter( int index ) => values[index] - 1;

	internal MapParameters( Level level )
	{
		for ( int i = 0; i < values.Length; i++ )
		{
			int hi = level.Entities[i] >> 8, wall = level.Geometry[i];
			if ( hi is 0xfe or 0xfb or 0xf5 || (hi == 0xf8 && wall is 45 or 57) )
			{
				values[i] = -1;
				if ( ++i < values.Length ) values[i] = -1;
			}
			else if ( hi == 0xfa || wall is 158 or 159 or 160 ) values[i] = -1;
			else if ( i + 1 < values.Length && level.Entities[i + 1] >> 8 == 0xfa )
				values[i] = (short)((level.Entities[i + 1] & 255) + 1);
		}
	}

	internal IEnumerable<(int Cell, int Kind, int Page)> Environment( Level level, int skill )
	{
		for ( int cell = 0; cell < 4096; cell++ )
		{
			int index = cell ^ 63;
			if ( Consumed( index ) ) continue;
			var (kind, page) = level.Entities[index] switch
			{
				81 => (1, 85),
				82 => (2, 89),
				79 => (3, 93),
				206 => (4, 710),
				207 when skill >= 2 => (4, 710),
				208 when skill == 3 => (4, 710),
				210 => (5, 713),
				211 when skill >= 2 => (5, 713),
				212 when skill == 3 => (5, 713),
				178 => (6, 96),
				179 => (7, 101),
				_ => (0, 0)
			};
			if ( kind != 0 ) yield return (cell, kind, page);
		}
	}
}

internal readonly record struct ActorSpawn( int Cell, string Name, int Yaw, bool Patrol, bool Ambush, int Parameter, int Contents, bool Fixed )
{
	internal static IEnumerable<ActorSpawn> Scan( Level level, int skill, MapParameters metadata )
	{
		for ( int cell = 0; cell < 4096; cell++ )
		{
			int i = cell ^ 63;
			if ( metadata.Consumed( i ) ) continue;
			int value = level.Entities[i];
			var row = ActorTable.Lookup( value );
			if ( row.Name == null || row.Skill > skill ) continue;
			int param = metadata.Parameter( i );
			if ( row.Name == "podegg" && (value == 276 && skill < 2 || value == 294 && skill < 3) ) param = 255;
			bool turret = row.Name == "hangterrot" && value is >= 224 and <= 227 or >= 242 and <= 245 or >= 368 and <= 371;
			bool ambush = row.Ambush || (row.Stand && level.Geometry[i] == 106);
			int facing = row.Exact ? 0 : value - row.Code;
			yield return new( cell, row.Name, (270 + facing * 90) % 360, row.Patrol, ambush, param, row.Contents, turret );
		}
	}
}
