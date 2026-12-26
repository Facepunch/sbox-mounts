using System;
using System.Collections.Generic;
using System.Text;

namespace BlakeStone;

internal sealed class HintBank
{
	internal readonly List<string>[] Lines = [[], [], []];

	internal HintBank( byte[] nodes, byte[] offsets, byte[] data )
	{
		int first = (offsets.Length / 3 - 1) switch { 212 => 175, 223 => 181, 225 => 183, _ => -1 };
		if ( first < 0 ) return;
		for ( int i = 0; i < Lines.Length; i++ )
		{
			string bank = Encoding.Latin1.GetString( InfoFont.Expand( nodes, offsets, data, first + i ) );
			int start = 0;
			int end;
			while ( (end = bank.IndexOf( "^XX", start, StringComparison.Ordinal )) >= 0 )
			{
				Lines[i].Add( bank[start..(end + 3)].TrimStart( '\r', '\n' ).Replace( "\n", "" ) );
				start = end + 3;
			}
		}
	}
}

internal sealed class HintPools
{
	internal readonly List<int>[] Pools = [[], [], []];
	internal readonly List<int> General = [];
	internal readonly Dictionary<int, List<int>> Local = [];

	internal HintPools( Areas areas )
	{
		bool tail = false;
		for ( int cell = 0; cell < 4096; cell++ )
		{
			int code = areas.Map.Entities[cell ^ 63], kind = (code >> 8) - 0xf1;
			if ( (uint)kind >= 3 ) continue;
			int index = code & 255;
			Pools[kind].Add( index );
			if ( kind != 0 ) continue;
			int area = areas.Number( cell % 64, cell / 64, out _ );
			if ( area is <= 0 or >= 45 ) tail = true;
			if ( tail ) General.Add( index );
			else
			{
				if ( !Local.TryGetValue( area, out var group ) ) Local[area] = group = [];
				group.Add( index );
			}
		}
	}
}

internal sealed class Conversation
{
	internal bool Asked { get; set; }
	internal bool MustAttack { get; set; }
	internal bool Ammo = true, Tokens = true;
	int lastArea = -1;
	int? specific, general;

	internal string Hint( HintBank bank, HintPools pools, int kind, int area, Func<int, int> pick )
	{
		var lines = bank.Lines[kind];
		var pool = pools.Pools[kind];
		int? index = null;
		if ( kind == 0 )
		{
			if ( pools.Local.TryGetValue( area, out var group ) )
			{
				if ( lastArea != area ) specific = null;
				lastArea = area;
				index = specific ??= group[pick( group.Count )];
			}
			else
			{
				pool = pools.General;
				index = general;
			}
		}
		index ??= pool.Count > 0 ? pool[pick( pool.Count )] : lines.Count > 0 ? 1 + pick( lines.Count ) : 1;
		if ( kind == 0 && !pools.Local.ContainsKey( area ) ) general = index;
		if ( index > 0 && index <= lines.Count ) return lines[index.Value - 1];
		string label = kind == 0 ? "INFORMANT" : kind == 1 ? "NICE" : "MEAN";
		return $"[MISSING {label} HINT #{index}]";
	}

	internal (string Text, int Cue) Gift( Supplies kit, Func<int, int> pick )
	{
		if ( Asked && Ammo && kit.Charge < 100 )
		{
			kit.Charge = Math.Min( 100, kit.Charge + 1 + pick( 8 ) );
			Ammo = false;
			return (" HEY BLAKE,\r TAKE MY CHARGE PACK!", 31);
		}
		if ( Asked && Tokens && kit.Tokens < 25 )
		{
			kit.Tokens = Math.Min( 25, kit.Tokens + 5 );
			Tokens = false;
			return (" HEY BLAKE,\r TAKE MY FOOD TOKENS!", 96);
		}
		return (null, -1);
	}
}
