using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.CallOfDuty.Formats;

/// <summary>A number that is picked between two.</summary>
public readonly record struct Span2( float Low, float High )
{
	public float Pick( float share ) => Low + (High - Low) * share;
}

/// <summary>A place that is picked in a box.</summary>
public readonly record struct Span3( Vec3 Low, Vec3 High );

/// <summary>A value that changes over the life of a particle.</summary>
/// <param name="Bend">Where along the way it begins or how fast it swings, depending on how it changes.</param>
public sealed record EffectCurve( Span3 Start, Span3 End, bool Changes, string Kind, Span2 Bend );

/// <summary>One thing that an effect is made of.</summary>
public sealed class EffectPart
{
	readonly Dictionary<string, string[]> _values = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Particle, line, tail, light, decal and so on, in small letters.</summary>
	public string Kind { get; init; }
	public HashSet<string> Flags { get; } = new( StringComparer.OrdinalIgnoreCase );
	public HashSet<string> SpawnFlags { get; } = new( StringComparer.OrdinalIgnoreCase );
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
	static string[] CurveNames => ["rgb", "alpha", "size", "size2", "length"];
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
		var words = ShaderScript.Clean( text ).Split( '\n' ).Select( x => x.Split( (char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries ) ).Where( x => x.Length > 0 ).ToArray();
		var parts = new List<EffectPart>();
		EffectPart part = null;
		string block = null;
		var inside = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
		var list = new List<string>();
		string before = null;
		foreach ( var line in words )
		{
			var first = line[0].ToLowerInvariant();
			if ( first is "{" or "[" )
			{
				if ( part is null ) part = new() { Kind = before ?? "" };
				else block = before;
				inside = new( StringComparer.OrdinalIgnoreCase );
				list = [];
				// Something can follow on the same line
				if ( line.Length > 1 && line[^1] is not ("}" or "]") && first == "[" ) list.AddRange( line[1..] );
			}
			else if ( first is "}" or "]" )
			{
				if ( block is not null )
				{
					if ( CurveNames.Contains( block ) ) part.Curves[block] = Curve( inside );
					else if ( ListNames.Contains( block ) ) part.Lists[block] = list.ToArray();
					block = null;
				}
				else if ( part is not null )
				{
					parts.Add( part );
					part = null;
				}
			}
			else if ( block is not null )
			{
				inside[first] = line[1..];
				list.Add( string.Join( ' ', line ) );
			}
			else if ( part is not null && line.Length > 1 ) part.Set( first, line[1..] );
			before = first;
		}
		return parts.ToArray();
	}

	static EffectCurve Curve( Dictionary<string, string[]> values )
	{
		var start = values.TryGetValue( "start", out var from ) ? Box( from ) : new( new( 1, 1, 1 ), new( 1, 1, 1 ) );
		bool changes = values.TryGetValue( "end", out var to );
		var kinds = values.GetValueOrDefault( "flags" ) ?? [];
		var bend = values.GetValueOrDefault( "parm" ) ?? values.GetValueOrDefault( "parms" ) ?? [];
		float low = bend.Length > 0 ? GameWorld.Number( bend[0] ) : 0;
		return new( start, changes ? Box( to ) : start, changes, (kinds.FirstOrDefault() ?? "").ToLowerInvariant(), new( low, bend.Length > 1 ? GameWorld.Number( bend[1] ) : low ) );
	}
}
