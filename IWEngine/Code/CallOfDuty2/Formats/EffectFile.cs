using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>A number that is picked between two.</summary>
public readonly record struct Span2( float Low, float High )
{
	public float Pick( float share ) => Low + (High - Low) * share;
}

/// <summary>A place that is picked in a box.</summary>
public readonly record struct Span3( Vec3 Low, Vec3 High );

/// <summary>A value that changes over the life of a particle.</summary>
/// <param name="Points">When it has which value, from 0 to 1.</param>
public sealed record EffectCurve( (float When, Vec3 Value)[] Points, Vec3 Scale )
{
	public Vec3 At( float share )
	{
		if ( Points.Length == 0 ) return new();
		int next = 0;
		while ( next < Points.Length && Points[next].When <= share ) next++;
		if ( next == 0 ) return Points[0].Value;
		if ( next == Points.Length ) return Points[^1].Value;
		var (a, b) = (Points[next - 1], Points[next]);
		float way = b.When <= a.When ? 1 : (share - a.When) / (b.When - a.When);
		return a.Value * (1 - way) + b.Value * way;
	}
}

/// <summary>One thing that an effect is made of.</summary>
public sealed class EffectPart
{
	readonly Dictionary<string, string[]> _values = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Particle, line, tail, light, decal and so on, in small letters.</summary>
	public string Kind { get; init; }
	public HashSet<string> Flags { get; } = new( StringComparer.OrdinalIgnoreCase );
	public HashSet<string> SpawnFlags { get; } = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>Those that end in "Rand" are another way that the same value can go.</summary>
	public Dictionary<string, EffectCurve> Curves { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, string[]> Lists { get; } = new( StringComparer.OrdinalIgnoreCase );

	public string[] Pictures => Lists.GetValueOrDefault( "shaders" ) ?? Lists.GetValueOrDefault( "shader" ) ?? [];
	public string[] Models => Lists.GetValueOrDefault( "models" ) ?? Lists.GetValueOrDefault( "model" ) ?? [];
	public string[] Sounds => Lists.GetValueOrDefault( "sounds" ) ?? Lists.GetValueOrDefault( "sound" ) ?? [];
	/// <summary>Other effects that it brings along.</summary>
	public string[] Plays => Lists.GetValueOrDefault( "playfx" ) ?? [];
	public string[] Trails => Lists.GetValueOrDefault( "emitfx" ) ?? [];
	public string[] Impacts => Lists.GetValueOrDefault( "impactfx" ) ?? [];
	public string[] Ends => Lists.GetValueOrDefault( "deathfx" ) ?? [];

	internal void Set( string name, string[] words )
	{
		if ( name is "flags" or "flag" ) Flags.UnionWith( words );
		else if ( name is "spawnflags" or "spawnflag" ) SpawnFlags.UnionWith( words );
		else _values[name] = words;
	}

	/// <summary>A number, or one between two.</summary>
	public Span2 Range( string name, float otherwise = 0 )
	{
		if ( !_values.TryGetValue( name, out var words ) || words.Length == 0 ) return new( otherwise, otherwise );
		float low = GameWorld.Number( words[0], otherwise );
		return new( low, words.Length > 1 ? GameWorld.Number( words[1], low ) : low );
	}

	/// <summary>Three numbers, or some between two sets of three.</summary>
	public Span3 Box( string name ) => _values.TryGetValue( name, out var words ) ? EffectFile.Box( words ) : default;
}

/// <summary>Reads the game's effects, which are plain text.</summary>
public static class EffectFile
{
	static string[] ListNames => ["shaders", "shader", "models", "model", "sounds", "sound", "playfx", "emitfx", "impactfx", "deathfx"];

	internal static Span3 Box( string[] words )
	{
		float at( int i ) => i < words.Length ? GameWorld.Number( words[i] ) : 0;
		// One number counts for all three
		var low = words.Length is 1 or 2 ? new Vec3( at( 0 ), at( 0 ), at( 0 ) ) : new( at( 0 ), at( 1 ), at( 2 ) );
		return new( low, words.Length >= 6 ? new( at( 3 ), at( 4 ), at( 5 ) ) : words.Length == 2 ? new( at( 1 ), at( 1 ), at( 1 ) ) : low );
	}

	public static EffectPart[] Read( string text )
	{
		var parts = new List<EffectPart>();
		EffectPart part = null;
		// What's around this line, from the outside to the inside
		var blocks = new Stack<string>();
		var (list, points, sides) = (new List<string>(), new List<(float, Vec3)>(), new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase ));
		string before = "";
		foreach ( var line in Remarks.Clean( text ).Split( '\n' ).Select( x => x.Split( (char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries ) ).Where( x => x.Length > 0 ) )
		{
			var first = line[0].ToLowerInvariant();
			if ( first is "{" or "[" )
			{
				blocks.Push( before );
				if ( blocks.Count == 1 ) part = new() { Kind = before };
				else if ( blocks.Count == 2 )
				{
					(list, points) = ([], []);
					sides = new( StringComparer.OrdinalIgnoreCase );
				}
			}
			else if ( first is "}" or "]" )
			{
				if ( !blocks.TryPop( out var ended ) || part is null ) continue;
				if ( blocks.Count == 0 )
				{
					parts.Add( part );
					part = null;
				}
				else if ( blocks.Count == 1 && ListNames.Contains( ended ) ) part.Lists[ended] = list.ToArray();
				else if ( blocks.Count == 1 && Curve( points, sides ) is { } curve ) part.Curves[ended] = curve;
			}
			else if ( blocks.Count == 3 && blocks.Peek() == "curve" ) points.Add( Point( line, IsThree( blocks.ElementAt( 1 ) ) ) );
			else if ( blocks.Count >= 2 )
			{
				list.Add( string.Join( ' ', line ) );
				sides[first] = line[1..];
			}
			else if ( part is not null && line.Length > 1 ) part.Set( first, line[1..] );
			before = first;
		}
		return parts.ToArray();
	}

	static bool IsThree( string curve ) => curve.StartsWith( "rgb" );

	/// <summary>Lines about a single number go on with the next one, which isn't needed.</summary>
	static (float, Vec3) Point( string[] words, bool three )
	{
		float at( int i ) => i < words.Length ? GameWorld.Number( words[i] ) : 0;
		return (at( 0 ), three ? new( at( 1 ), at( 2 ), at( 3 ) ) : new( at( 1 ), at( 1 ), at( 1 ) ));
	}

	/// <param name="sides">Some only have a start and an end, like in the game before this one.</param>
	static EffectCurve Curve( List<(float, Vec3)> points, Dictionary<string, string[]> sides )
	{
		if ( points.Count > 0 )
		{
			var scale = sides.TryGetValue( "scale", out var words ) ? Box( words ).Low : new( 1, 1, 1 );
			return new( points.ToArray(), scale );
		}
		if ( !sides.ContainsKey( "start" ) && !sides.ContainsKey( "end" ) ) return null;
		var start = sides.TryGetValue( "start", out var from ) ? Box( from ).Low : new( 1, 1, 1 );
		return new( [(0, start), (1, sides.TryGetValue( "end", out var to ) ? Box( to ).Low : start)], new( 1, 1, 1 ) );
	}
}
