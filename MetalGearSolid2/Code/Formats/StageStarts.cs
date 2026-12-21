using System;
using System.Collections.Generic;
using System.Linq;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>
/// A place the stage scripts start Snake: MGS2 space (mm) and facing (4096 a turn, 0 = +Z, 1024 = +X, as the soldiers'). <see cref="From"/> is
/// the script it was read from, <see cref="To"/> the stage named by the exit block it sits in (null: the script's own
/// start, set when the stage places Snake itself).
/// </summary>
public sealed record StartSet( string From, int Offset, string? To, Vector3 At, float Yaw );

/// <summary>
/// The player's starts, as the stage scripts give them. Each is four variable assignments in a row,
/// <c>39 19 &lt;var u24 BE&gt; &lt;value&gt; b6 a0</c>, to Snake's x (0x90), y (0xAB0), z (0x94) and facing (0xAA8). One
/// inside an exit block is where Snake arrives in the stage that block names (<c>07 05 "w01a" 00</c> follows within
/// 200 bytes), so most of a stage's starts are written by its neighbours' scripts. Decoded with the Perfect Dark mount's
/// session; see docs/formats/gcx.md.
/// </summary>
public static class StageStarts
{
	const uint X = 0x90, Y = 0xAB0, Z = 0x94, Facing = 0xAA8;

	// The opening cinematic hands control to Snake on the aft deck.
	// Its first transfer is also the first w00a entry in the stage selector.
	public static StartSet? Opening( IFileSource fs ) =>
		StageProps.ScriptBytes( fs, "d01t" ) is { } data
			? Read( "d01t", data ).FirstOrDefault( s => s.To == TankerStages.OpeningDeck )
			: null;

	public static List<StartSet> Read( string stage, ReadOnlySpan<byte> d )
	{
		var o = new List<StartSet>();
		for ( int i = 0; i + 8 < d.Length; i++ )
		{
			int j = i; var vals = new Dictionary<uint, int>();
			for ( int k = 0; k < 4 && j + 7 < d.Length && d[j] is >= 0x37 and <= 0x3b && d[j + 1] == 0x19; k++ )
			{
				uint v = (uint)( d[j + 2] << 16 | d[j + 3] << 8 | d[j + 4] ); byte t = d[j + 5]; int n, val;
				if ( t == 1 ) { val = (short)( d[j + 6] | d[j + 7] << 8 ); n = 3; }
				else if ( t == 2 ) { val = d[j + 6]; n = 2; }
				else if ( t == 9 && j + 9 < d.Length ) { val = d[j + 6] | d[j + 7] << 8 | d[j + 8] << 16 | d[j + 9] << 24; n = 5; }
				else if ( t >= 0xC1 ) { val = t - 0xC1; n = 1; }
				else break;
				// The assignment header includes the encoded value length.
				// Deck height zero is a single-byte literal, prefixed by 0x37.
				if ( d[j] != 0x36 + n || j + 6 + n >= d.Length || d[j + 5 + n] != 0xb6 || d[j + 6 + n] != 0xa0 ) break;
				vals[v] = val; j += 5 + n + 2;   // the value, then b6 a0
			}
			if ( !( vals.TryGetValue( X, out var x ) && vals.TryGetValue( Y, out var y ) && vals.TryGetValue( Z, out var z ) && vals.TryGetValue( Facing, out var f ) ) ) continue;
			string? to = null;
			for ( int a = j; a + 6 < d.Length && a < j + 200; a++ )
				if ( d[a] == 7 && d[a + 1] == 5 && d[a + 2] == 'w' && d[a + 3] == '0' && d[a + 6] == 0 ) { to = System.Text.Encoding.ASCII.GetString( d.Slice( a + 2, 4 ) ); break; }
			o.Add( new StartSet( stage, i, to, new Vector3( x, y, z ), f ) );
			i = j - 1;
		}
		return o;
	}

	/// <summary>
	/// The starts for <paramref name="stage"/>, best first: its own script's starts (the first is the one taken with
	/// fresh variables), then the arrivals other stages' exits name it in.
	/// </summary>
	public static IEnumerable<StartSet> For( string stage, IEnumerable<StartSet> everyStagesStarts )
	{
		var all = everyStagesStarts.ToList();
		return all.Where( s => s.From == stage && s.To is null ).Concat( all.Where( s => s.To == stage && s.From != stage ) );
	}
}
