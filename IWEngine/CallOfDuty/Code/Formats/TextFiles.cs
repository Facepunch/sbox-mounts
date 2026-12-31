using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CallOfDuty.Formats;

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
public sealed record FontFile( FontGlyph[] Glyphs, float Height )
{
	const int Count = 256, NameSize = 32;

	public static FontFile Read( byte[] file )
	{
		var reader = new ByteReader( file );
		var glyphs = new FontGlyph[Count];
		for ( int i = 0; i < Count; i++ )
		{
			reader.Take( 8 );
			var (top, left, advance) = (reader.F32(), reader.F32(), reader.F32());
			int width = reader.I32(), height = reader.I32();
			var (u0, v0, u1, v1) = (reader.F32(), reader.F32(), reader.F32(), reader.F32());
			reader.I32();
			var picture = reader.Text( NameSize ).Replace( '\\', '/' ).ToLowerInvariant();
			glyphs[i] = new( left, top, advance, width, height, u0, v0, u1, v1, picture.LastIndexOf( '.' ) > 0 ? picture[..picture.LastIndexOf( '.' )] : picture );
		}
		return new( glyphs, glyphs.Max( x => x.Top ) );
	}
}

/// <summary>An effect that a map's script puts somewhere.</summary>
/// <param name="Delay">Seconds from one to the next, or 0 for just once.</param>
public sealed record PlacedEffect( string Effect, Vec3 At, Vec3 Way, float Delay );

/// <summary>What the scripts of a map say about it.</summary>
public sealed class MapScript
{
	/// <summary>Where fog begins and where it hides everything, with its colour. Null without fog.</summary>
	public (float Start, float End, Vec3 Color)? Fog { get; private set; }
	public string Ambience { get; private set; }
	public Dictionary<string, string> Settings { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<PlacedEffect> Effects { get; } = [];
	public List<(string Sound, Vec3 At)> Sounds { get; } = [];
	/// <summary>The effects that it has a name for.</summary>
	public Dictionary<string, string> Named { get; } = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>It plays effects wherever the map has a place with their name.</summary>
	public bool PlaysInPlace { get; private set; }

	/// <summary>How much of the density of fog that never ends is left where the engine's has to end.</summary>
	const float FogReach = 1.6f;

	public static MapScript Read( params string[] texts )
	{
		var script = new MapScript();
		var names = script.Named;
		var spots = new Dictionary<string, Vec3>();
		foreach ( var line in texts.Where( x => x is not null ).SelectMany( x => ShaderScript.Clean( x ).Split( ';', '\n' ) ).Select( x => x.Trim() ) )
		{
			if ( line.StartsWith( "level._effect[" ) && Quoted( line ) is [var id, var file, ..] ) names[id] = file;
			else if ( line.StartsWith( "game[" ) && Quoted( line ) is [var setting, var value, ..] ) script.Settings[setting] = value;
			else if ( line.StartsWith( "ambientplay", StringComparison.OrdinalIgnoreCase ) && Quoted( line ) is [var sound, ..] ) script.Ambience = sound;
			else if ( line.StartsWith( "setcullfog", StringComparison.OrdinalIgnoreCase ) && Numbers( line[line.IndexOf( '(' )..] ) is [var start, var end, var r, var g, var b, ..] ) script.Fog = (start, end, new( r, g, b ));
			// Fog that gets thicker evenly, by how much of everything it hides in each unit
			else if ( line.StartsWith( "setexpfog", StringComparison.OrdinalIgnoreCase ) && Numbers( line[line.IndexOf( '(' )..] ) is [> 0 and var density, var er, var eg, var eb, ..] ) script.Fog = (0, FogReach / density, new( er, eg, eb ));
			else if ( line.Contains( "effects[i].script_noteworthy, effects[i].origin" ) ) script.PlaysInPlace = true;
			else if ( Contains( line, "loopsoundinspace(" ) && Quoted( line ) is [var near, ..] && Numbers( line[..line.IndexOf( '"' )] ) is [var nx, var ny, var nz, ..] ) script.Sounds.Add( (near, new( nx, ny, nz )) );
			else if ( line.Contains( "spawn(\"script_model\"," ) && Numbers( line[(line.LastIndexOf( '"' ) + 1)..] ) is [var ox, var oy, var oz, ..] ) spots[line.Split( ' ', '=' )[0]] = new( ox, oy, oz );
			else if ( line.Contains( " playloopsound", StringComparison.OrdinalIgnoreCase ) && Quoted( line ) is [var hum, ..] && spots.TryGetValue( line.Split( ' ' )[0], out var spot ) ) script.Sounds.Add( (hum, spot) );
			else if ( Contains( line, "loopfx(", "oneshotfx(", "loopfxthread(" ) && Quoted( line ) is [var effect, ..] ) script.Place( names.GetValueOrDefault( effect ), line[(line.LastIndexOf( '"' ) + 1)..], line.Contains( "loop", StringComparison.OrdinalIgnoreCase ) );
			else if ( Contains( line, "loopsound(", "loopfxsound(" ) && Quoted( line ) is [var loop, ..] && Numbers( line[(line.IndexOf( '"' ) + loop.Length + 2)..] ) is [var x, var y, var z, ..] ) script.Sounds.Add( (loop, new( x, y, z )) );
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
