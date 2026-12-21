using System.Linq;
using System;
using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>
/// One actor-creating command from a stage script that names models: its actor kind and, per option, the models,
/// positions (mm, MGS2 space), rotations (4096 = one turn, about X, Y, Z) and scales (1 = 100%) it lists.
/// <see cref="ModelOffsets"/> runs parallel to <see cref="Models"/>: the x, y, z a -k model gives after its hash
/// (level pieces use it to repeat a corridor), zero otherwise.
/// </summary>
public sealed record GcxCommand( int Offset, uint Actor, uint[] Models, Vector3[] Positions, Vector3[] Rotations, Vector3[] Scales, Vector3[] ModelOffsets )
{
	/// <summary>-d given as x, y, z and a route name hash: where a soldier starts (mm, MGS2 space).</summary>
	public Vector3[] Starts { get; init; } = Array.Empty<Vector3>();

	/// <summary>-r given as a single number: a soldier's patrol route, an index into the stage's .hzx routes.</summary>
	public int? Route { get; init; }
	/// <summary>Soldier -h, in the same millimetres as his start.</summary>
	public int? Hearing { get; init; }

	/// <summary>The name hashes each option lists, by option letter (an item box's -s shadow card, say).</summary>
	public IReadOnlyDictionary<char, uint[]> Hashes { get; init; } = new Dictionary<char, uint[]>();
}

/// <summary>
/// Reads the model placements out of a compiled GCL stage script (assets/gcx/&lt;locale&gt;/_bp/scenerio_stage_&lt;id&gt;.gcx).
/// Only what placements need is decoded; see docs/formats/gcx.md. Never throws on short or odd data.
/// </summary>
public static class GcxReader
{
	/// <summary>
	/// The actor-creating call, "chara" (24-bit name hash 0x6592A7, stored LE), then a tag byte (0x08 mostly;
	/// 0x05, 0x09, 0x0C and 0x10 too), then the arguments.
	/// </summary>
	static readonly byte[] Call = { 0xA7, 0x92, 0x65 };
	static readonly byte[] Tags = { 0x05, 0x08, 0x09, 0x0C, 0x10 };

	/// <summary>The scripts' 24-bit name hash: for each byte, rotate left by 5 bits, then add the byte.</summary>
	public static uint NameHash( string name )
	{
		uint v = 0;
		foreach ( var b in System.Text.Encoding.ASCII.GetBytes( name ) )
			v = ( ( ( v << 5 ) | ( v >> 19 ) ) + b ) & 0xFFFFFF;
		return v;
	}

	/// <summary>Model placements, including the Deck 2 ceiling helper, in file order.</summary>
	public static IReadOnlyList<GcxCommand> ReadCommands( ReadOnlySpan<byte> data )
	{
		var result = new List<GcxCommand>();
		foreach ( var cmd in ReadAll( data ) ) if ( cmd.Models.Length > 0 ) result.Add( cmd );

		// Deck 2 wraps the ceiling actor (0xcbb124) in procedure 0x59e6b1.
		// The actor definition takes variables -m $1 -p 0 0 $2. Read its calls,
		// keeping separate instances of the same panel at different corridor joins.
		ReadOnlySpan<byte> ceiling = new byte[] { 0x7d, 0x0d, 0xb1, 0xe6, 0x59, 0x06 };
		int start = 0;
		while ( start + 15 <= data.Length )
		{
			int next = data[start..].IndexOf( ceiling );
			if ( next < 0 ) break;
			int at = start + next;
			start = at + ceiling.Length;
			if ( at + 15 > data.Length || data[at + 9] != 0x09 || data[at + 14] != 0 ) continue;
			int i = at + 5;
			if ( !TryValue( data, ref i, out var model ) || !TryValue( data, ref i, out var z ) ) continue;
			var panel = new GcxCommand( at, 0xcbb124, new[] { (uint)model.Number },
				new[] { new Vector3( 0, 0, z.Number ) }, Array.Empty<Vector3>(), Array.Empty<Vector3>(), new[] { Vector3.Zero } );
			int index = result.FindIndex( cmd => cmd.Offset > at );
			if ( index < 0 ) result.Add( panel );
			else result.Insert( index, panel );
		}
		return result;
	}

	/// <summary>Every actor-creating command, in file order.</summary>
	public static IReadOnlyList<GcxCommand> ReadAll( ReadOnlySpan<byte> data )
	{
		var result = new List<GcxCommand>();
		for ( int at = data.IndexOf( Call ); at >= 0; )
		{
			if ( at + Call.Length < data.Length && Array.IndexOf( Tags, data[at + Call.Length] ) >= 0 && ReadOne( data, at ) is { } cmd ) result.Add( cmd );
			int next = data[(at + 1)..].IndexOf( Call );
			at = next < 0 ? -1 : at + 1 + next;
		}
		return result;
	}

	static GcxCommand? ReadOne( ReadOnlySpan<byte> d, int start )
	{
		int i = start + Call.Length + 1;
		var args = new List<Value>();
		while ( true )
		{
			if ( TryValue( d, ref i, out var v ) ) { args.Add( v ); continue; }
			if ( i < d.Length && d[i] == 0x0D && i + 5 <= d.Length ) { i += 5; continue; }   // a 4-byte reference
			if ( i < d.Length && d[i] is >= 0x40 and <= 0x4F ) { i++; continue; }          // a flag byte before the options
			break;
		}
		if ( args.Count == 0 || !args[0].IsHash ) return null;
		var starts = new List<Vector3>();
		var hashes = new Dictionary<char, uint[]>();
		int? route = null, hearing = null;

		var models = new List<uint>(); var offsets = new List<Vector3>(); var pos = new List<Vector3>(); var rot = new List<Vector3>(); var dir = new List<Vector3>(); var scale = new List<Vector3>();
		// Options: 0x5N, then N bytes: the option letter and its values. 0x5D escapes longer ones: 0x5D, length, bytes.
		while ( i + 1 < d.Length && (d[i] & 0xF0) == 0x50 )
		{
			int head = 1, len = d[i] & 0x0F;
			if ( len == 0x0D ) { head = 2; len = d[i + 1]; }
			if ( len == 0 || i + head + len > d.Length ) break;
			char letter = (char)d[i + head];
			var body = d.Slice( i + head + 1, len - 1 );
			var vals = new List<Value>();
			int j = 0;
			while ( TryValue( body, ref j, out var v ) ) vals.Add( v );
			i += head + len;
			if ( vals.Exists( v => v.IsHash ) && !hashes.ContainsKey( letter ) )
				hashes[letter] = vals.Where( v => v.IsHash ).Select( v => (uint)v.Number ).ToArray();

			// Most actors list their models as -m; shutters, trays and pipes as -k.
			if ( letter is 'm' or 'k' )
			{
				for ( int k = 0; k < vals.Count; k++ )
				{
					if ( !vals[k].IsHash ) continue;
					models.Add( (uint)vals[k].Number );
					bool xyz = letter == 'k' && k + 3 < vals.Count && !vals[k + 1].IsHash && !vals[k + 2].IsHash && !vals[k + 3].IsHash;
					offsets.Add( xyz ? new Vector3( vals[k + 1].Number, vals[k + 2].Number, vals[k + 3].Number ) : Vector3.Zero );
				}
				continue;
			}
			if ( letter == 'h' && vals.Count == 1 && !vals[0].IsHash ) { hearing ??= vals[0].Number; continue; }
			if ( letter == 'r' && vals.Count == 1 && !vals[0].IsHash ) { route ??= vals[0].Number; continue; }
			if ( letter == 'd' && vals.Count == 4 && !vals[0].IsHash && !vals[1].IsHash && !vals[2].IsHash && vals[3].IsHash )
			{ starts.Add( new Vector3( vals[0].Number, vals[1].Number, vals[2].Number ) ); continue; }
			// Some actors (the hold hatches) give their facing as one number: a turn about the vertical, in 4096ths.
			if ( letter == 'd' && vals.Count == 1 && !vals[0].IsHash ) { dir.Add( new Vector3( 0, vals[0].Number, 0 ) ); continue; }
			if ( vals.Count != 3 || vals.Exists( v => v.IsHash ) ) continue;
			var vec = new Vector3( vals[0].Number, vals[1].Number, vals[2].Number );
			switch ( letter )
			{
				case 'p': pos.Add( vec ); break;
				case 'r': rot.Add( vec ); break;
				case 'd': dir.Add( vec ); break;   // doors give their facing as -d
				case 's': scale.Add( vec / 100f ); break;
			}
		}
		return new GcxCommand( start, (uint)args[0].Number, models.ToArray(), pos.ToArray(), (rot.Count > 0 ? rot : dir).ToArray(), scale.ToArray(), offsets.ToArray() ) { Starts = starts.ToArray(), Hashes = hashes, Route = route, Hearing = hearing };
	}

	readonly record struct Value( int Number, bool IsHash );

	/// <summary>
	/// 0x01 + s16 LE, 0x02 + u8, 0x09 + s32 LE, 0x06 + 24-bit name hash LE, or a small integer packed as 0xC1 + n.
	/// Anything else ends the run.
	/// </summary>
	static bool TryValue( ReadOnlySpan<byte> d, ref int i, out Value v )
	{
		v = default;
		if ( i >= d.Length ) return false;
		byte t = d[i];
		switch ( t )
		{
			case 0x01 when i + 3 <= d.Length: v = new( (short)(d[i + 1] | d[i + 2] << 8), false ); i += 3; return true;
			case 0x02 when i + 2 <= d.Length: v = new( d[i + 1], false ); i += 2; return true;
			case 0x09 when i + 5 <= d.Length: v = new( d[i + 1] | d[i + 2] << 8 | d[i + 3] << 16 | d[i + 4] << 24, false ); i += 5; return true;
			case 0x06 when i + 4 <= d.Length: v = new( d[i + 1] | d[i + 2] << 8 | d[i + 3] << 16, true ); i += 4; return true;
			case >= 0xC1: v = new( t - 0xC1, false ); i += 1; return true;
			default: return false;
		}
	}
}
