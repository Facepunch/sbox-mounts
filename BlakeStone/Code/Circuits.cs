using System;
using System.Collections.Generic;

namespace BlakeStone;

internal sealed class Circuits
{
	readonly List<(int X, int Y)>[] groups = new List<(int, int)>[15];
	readonly bool[] off = new bool[15 * 8];
	internal bool Enabled( int code ) => code < 0 || !off[code];
	internal void Flip( int code ) => off[code] = !off[code];

	internal static string Message( int code, bool on )
	{
		if ( code < 0 ) return "\r\r   WALL SWITCH NOT\r    OPERATIONAL!!";
		int floor = code / 8;
		var action = on ? "\r\r  ACTIVATING BARRIER" : "\r\r DEACTIVATING BARRIER";
		return action + (floor is 0 or >= 10 ? "\r  ON SECRET FLOOR " + (floor == 0 ? 1 : floor - 8) : "\r      ON FLOOR " + floor);
	}

	int Register( int floor, int target )
	{
		int x = target >> 8, y = target & 255;
		if ( floor >= 15 || x is < 1 or > 62 || y is < 1 or > 62 ) throw new InvalidOperationException( "Invalid AoG barrier target" );
		var rows = groups[floor] ??= [];
		int index = rows.IndexOf( (x, y) );
		if ( index < 0 )
		{
			index = rows.Count;
			if ( index >= 5 ) throw new InvalidOperationException( "Too many AoG barrier circuits" );
			rows.Add( (x, y) );
		}
		return floor * 8 + index;
	}

	internal void Connect( Level map, Dictionary<int, int> switches, Dictionary<int, int> fields )
	{
		int floor = map.Slot % 15;
		for ( int i = 0; i < 4096; i++ )
		{
			int cell = i ^ 63, icon = map.Entities[i];
			if ( map.Geometry[i] is 45 or 57 )
			{
				int target = icon & 255;
				switches.Add( cell, icon >> 8 == 0xf8 ? Register( target == 255 ? floor : target, map.Entities[i + 1] ) : -1 );
			}
			if ( map.Entities[cell] is 174 or 175 ) fields.Add( i, -1 );
		}
		if ( groups[floor] is not { } rows ) return;
		int Seed( int i ) => rows[i].Y * 64 + 63 - rows[i].X;
		// Claim all seeds first so a neighbouring flood cannot capture another seed.
		for ( int i = 0; i < rows.Count; i++ )
			if ( fields.ContainsKey( Seed( i ) ) ) fields[Seed( i )] = floor * 8 + i;
		var queue = new Queue<int>();
		for ( int i = 0; i < rows.Count; i++ )
		{
			queue.Enqueue( Seed( i ) );
			while ( queue.TryDequeue( out int cell ) )
			{
				if ( cell % 64 > 0 ) Claim( cell - 1 );
				Claim( cell + 64 );
				if ( cell % 64 < 63 ) Claim( cell + 1 );
				Claim( cell - 64 );
			}
			void Claim( int cell )
			{
				if ( !fields.TryGetValue( cell, out int code ) || code >= 0 ) return;
				fields[cell] = floor * 8 + i;
				queue.Enqueue( cell );
			}
		}
	}
}

internal struct BarrierPhase
{
	internal int Frame, Delay, Remaining;
	internal void Start( Func<int> random )
	{
		Frame = random() % 3;
		Remaining = Delay = 20 + (random() & 7);
	}
	internal void Advance( int tics, bool enabled, Func<int> random )
	{
		if ( Frame == 3 )
		{
			if ( enabled ) Start( random );
		}
		else if ( !enabled ) { Frame = 3; Delay = Remaining = 0; }
		else if ( Remaining > 0 ) Remaining = Math.Max( 0, Remaining - tics );
		else { Frame = (Frame + 1) % 3; Remaining = Delay; }
	}
}
