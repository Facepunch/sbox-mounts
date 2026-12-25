using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CallOfDuty2.Formats;

/// <summary>Reads the game's texts in the language it was installed in.</summary>
public static class StringTable
{
	const string Reference = "REFERENCE", Text = "LANG_";

	/// <param name="file">The file's own name, which all of its texts begin with.</param>
	public static IEnumerable<(string Name, string Text)> Read( string file, string text )
	{
		string name = null;
		foreach ( var line in text.Split( '\n' ).Select( x => x.Trim() ) )
			if ( line.StartsWith( Reference ) ) name = line[Reference.Length..].Trim();
			else if ( name is not null && line.StartsWith( Text ) && line.IndexOf( '"' ) is >= 0 and var from && line.LastIndexOf( '"' ) is var to && to > from )
			{
				yield return ($"{file}_{name}".ToUpperInvariant(), line[(from + 1)..to].Replace( "\\n", "\n" ));
				name = null;
			}
	}
}

/// <param name="Top">How far above the line it begins.</param>
/// <param name="U0">Its place in the picture, from 0 to 1.</param>
public sealed record FontGlyph( float Left, float Top, float Advance, int Width, int Height, float U0, float V0, float U1, float V1, string Picture );

/// <summary>One of the game's typefaces.</summary>
public sealed record FontFile( Dictionary<char, FontGlyph> Glyphs, float Height )
{
	const string Picture = "fonts/gamefonts";

	public static FontFile Read( byte[] file )
	{
		var reader = new ByteReader( file );
		reader.U32();
		var (height, count) = (reader.I32(), reader.I32());
		reader.U32();
		var glyphs = new Dictionary<char, FontGlyph>();
		for ( int i = 0; i < count; i++ )
		{
			char letter = (char)reader.U16();
			int left = (sbyte)reader.U8(), top = -(sbyte)reader.U8(), advance = reader.U8(), width = reader.U8(), high = reader.U8();
			reader.U8();
			glyphs[letter] = new( left, top, advance, width, high, reader.F32(), reader.F32(), reader.F32(), reader.F32(), Picture );
		}
		return new( glyphs, height );
	}
}

/// <summary>Takes out of the game's texts what's only there for people.</summary>
public static class Remarks
{
	public static string Clean( string text )
	{
		var output = new StringBuilder( text.Length );
		for ( int i = 0; i < text.Length; i++ )
		{
			if ( text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/' ) i = text.IndexOf( '\n', i ) is >= 0 and var end ? end : text.Length;
			else if ( text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*' )
			{
				i = text.IndexOf( "*/", i + 2, StringComparison.Ordinal ) is >= 0 and var over ? over + 1 : text.Length;
				continue;
			}
			if ( i < text.Length && text[i] != '\r' ) output.Append( text[i] );
		}
		return output.ToString();
	}
}

/// <summary>An effect that a map's script puts somewhere.</summary>
/// <param name="Delay">Seconds from one to the next, or 0 for just once.</param>
public sealed record PlacedEffect( string Effect, Vec3 At, Vec3 Way, float Delay );

/// <summary>What the scripts of a map say about it.</summary>
public sealed class MapScript
{
	/// <summary>How much of what's behind it a unit of air hides, and its colour. Null without fog.</summary>
	public (float Density, Vec3 Color)? Fog { get; private set; }
	/// <summary>Round places that kill, such as roofs where nobody should get.</summary>
	public List<(Vec3 At, float Radius, float Height)> Deadly { get; } = [];
	public string Ambience { get; private set; }
	public Dictionary<string, string> Settings { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<PlacedEffect> Effects { get; } = [];
	public List<(string Sound, Vec3 At)> Sounds { get; } = [];

	public static MapScript Read( params string[] texts )
	{
		var script = new MapScript();
		var names = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var line in texts.Where( x => x is not null ).SelectMany( x => Remarks.Clean( x ).Split( ';', '\n' ) ).Select( x => x.Trim() ) )
		{
			if ( line.StartsWith( "level._effect[" ) && Quoted( line ) is [var id, var file, ..] ) names[id] = file;
			else if ( line.StartsWith( "game[" ) && Quoted( line ) is [var name, var value, ..] ) script.Settings[name] = value;
			else if ( line.StartsWith( "ambientplay", StringComparison.OrdinalIgnoreCase ) && Quoted( line ) is [var sound, ..] ) script.Ambience = sound;
			else if ( line.StartsWith( "setexpfog", StringComparison.OrdinalIgnoreCase ) && Numbers( line[line.IndexOf( '(' )..] ) is [var density, var r, var g, var b, ..] ) script.Fog = (density, new( r, g, b ));
			else if ( line.StartsWith( "level.killtriggers[" ) && line.IndexOf( '=' ) is > 0 and var equals && line.IndexOf( "]." ) is > 0 and var dot )
			{
				var (setting, numbers) = (line[(dot + 2)..equals].Trim(), Numbers( line[(equals + 1)..] ));
				if ( setting == "origin" && numbers.Length >= 3 ) script.Deadly.Add( (new( numbers[0], numbers[1], numbers[2] ), 0, 0) );
				else if ( script.Deadly.Count > 0 && numbers.Length > 0 && setting == "radius" ) script.Deadly[^1] = script.Deadly[^1] with { Radius = numbers[0] };
				else if ( script.Deadly.Count > 0 && numbers.Length > 0 && setting == "height" ) script.Deadly[^1] = script.Deadly[^1] with { Height = numbers[0] };
			}
			else if ( !line.Contains( "exploder", StringComparison.OrdinalIgnoreCase ) && Contains( line, "loopfx(", "oneshotfx(", "loopfxthread(" ) && Quoted( line ) is [var effect, ..] ) script.Place( names.GetValueOrDefault( effect ), line[(line.LastIndexOf( '"' ) + 1)..], line.Contains( "loop", StringComparison.OrdinalIgnoreCase ) );
			else if ( Contains( line, "loopsound(", "loopfxsound(", "soundfx(" ) && Quoted( line ) is [var loop, ..] && Numbers( line[(line.IndexOf( '"' ) + loop.Length + 2)..] ) is [var x, var y, var z, ..] ) script.Sounds.Add( (loop, new( x, y, z )) );
		}
		return script;
	}

	void Place( string effect, string rest, bool loops )
	{
		if ( effect is null || Numbers( rest ) is not [var x, var y, var z, var delay, ..] numbers ) return;
		var at = new Vec3( x, y, z );
		var way = numbers.Length >= 7 ? new Vec3( numbers[4], numbers[5], numbers[6] ) + at * -1 : new( 0, 0, 1 );
		Effects.Add( new( effect, at, way, loops ? MathF.Max( 0.05f, delay ) : 0 ) );
	}

	static bool Contains( string line, params string[] words ) => words.Any( x => line.Replace( " ", "" ).Contains( x, StringComparison.OrdinalIgnoreCase ) );

	static string[] Quoted( string line ) => line.Split( '"' ).Where( ( _, i ) => i % 2 == 1 ).ToArray();

	static float[] Numbers( string line ) => line.Split( (char[])[' ', ',', '(', ')', '\t'], StringSplitOptions.RemoveEmptyEntries ).Select( x => GameWorld.Number( x, float.NaN ) ).Where( x => !float.IsNaN( x ) ).ToArray();
}
