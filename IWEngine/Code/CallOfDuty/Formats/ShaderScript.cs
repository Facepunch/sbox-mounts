using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.CallOfDuty.Formats;

/// <summary>How something covers what's behind it.</summary>
public enum Blending { None, Cut, Blend, Add, Darken }

/// <summary>What one of the game's surfaces looks like.</summary>
/// <param name="Picture">Its picture without an ending, or null when it can't be seen.</param>
/// <param name="Fades">Its vertices say how much of it is left.</param>
/// <param name="Lifted">It lies on something else.</param>
/// <param name="Sky">The start of the names of the six pictures of the sky, or null.</param>
/// <param name="Scroll">How much of the picture goes by each second.</param>
public sealed record SurfaceLook( string Name, string Picture, Blending Blending, bool TwoSided = false, bool Fades = false, bool Lifted = false, bool Hidden = false, string Sky = null, bool Water = false, float ScrollU = 0, float ScrollV = 0 )
{
	/// <summary>Surfaces without a script get their look from how the picture is called.</summary>
	public static SurfaceLook ByName( string name )
	{
		var last = name[(name.LastIndexOf( '/' ) + 1)..];
		var kind = last.Contains( '@' ) ? last[..last.IndexOf( '@' )] : "";
		var blending = kind.Contains( "masked" ) ? Blending.Cut : kind.StartsWith( "decal" ) && !kind.Contains( "nomask" ) && !kind.Contains( "solid" ) || kind.Contains( "blend" ) || kind is "glass" ? Blending.Blend
			: kind.Contains( "foliage" ) || kind == "metal_fence" || kind == "metal_fence_nonsolid" ? Blending.Cut : Blending.None;
		return new( name, name, blending, kind.Contains( "cullnone" ) || kind.Contains( "foliage" ), Lifted: kind.StartsWith( "decal" ) );
	}
}

/// <summary>Reads the scripts that describe surfaces which are more than a picture.</summary>
public static class ShaderScript
{
	public static IEnumerable<SurfaceLook> Read( string text )
	{
		var lines = Clean( text ).Split( '\n' ).SelectMany( Split ).ToArray();
		for ( int i = 0; i < lines.Length; i++ )
		{
			if ( lines[i] is "{" or "}" || lines.ElementAtOrDefault( i + 1 ) != "{" ) continue;
			var name = lines[i].ToLowerInvariant();
			var body = new List<(int Depth, string[] Words)>();
			int depth = 0;
			for ( i++; i < lines.Length; i++ )
			{
				if ( lines[i] == "{" ) depth++;
				else if ( lines[i] == "}" ) { if ( --depth == 0 ) break; }
				else body.Add( (depth, lines[i].ToLowerInvariant().Split( (char[])null, StringSplitOptions.RemoveEmptyEntries )) );
				if ( lines[i] == "{" ) body.Add( (depth, [lines[i]]) );
			}
			yield return Describe( name, body );
		}
	}

	/// <summary>Braces can be on the same line as something else.</summary>
	static IEnumerable<string> Split( string line ) => line.Replace( "{", "\n{\n" ).Replace( "}", "\n}\n" ).Split( '\n' ).Select( x => x.Trim() ).Where( x => x.Length > 0 );

	/// <summary>Leave out everything that's only there for people.</summary>
	public static string Clean( string text )
	{
		var output = new System.Text.StringBuilder( text.Length );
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

	static SurfaceLook Describe( string name, List<(int Depth, string[] Words)> body )
	{
		bool says( string word, string value = null ) => body.Any( x => x.Words[0] == word && (value is null || x.Words.Contains( value )) );
		var sky = body.Where( x => x.Words[0] == "skyparms" && x.Words.Length > 1 ).Select( x => x.Words[1] ).FirstOrDefault( x => x != "-" );

		// The first layer that shows a picture of its own and isn't there for old or special graphics cards
		var layers = new List<List<string[]>>();
		foreach ( var (depth, words) in body )
		{
			if ( depth == 2 && words[0] == "{" ) layers.Add( [] );
			else if ( depth >= 2 && layers.Count > 0 ) layers[^1].Add( words );
		}
		string pictureOf( List<string[]> layer ) => layer.Where( x => x[0] is "map" or "clampmap" or "animmap" && x.Length > 1 ).Select( x => x.Last( y => y != "nextbundle" ) ).FirstOrDefault( x => !x.StartsWith( '$' ) );
		bool special( List<string[]> layer ) => layer.Any( x => x[0] is "perlight" || x[0] == "tcgen" && x.Contains( "environment" ) );
		var seen = layers.Where( x => pictureOf( x ) is not null ).ToArray();
		var layer = seen.FirstOrDefault( x => !special( x ) ) ?? seen.FirstOrDefault();
		var picture = layer is null ? null : pictureOf( layer );
		if ( picture is not null && picture.LastIndexOf( '.' ) > picture.LastIndexOf( '/' ) ) picture = picture[..picture.LastIndexOf( '.' )];

		// Later layers can be glass with a frame, where the first word on it counts
		string[] blend = null;
		foreach ( var words in layer ?? [] )
		{
			if ( words[0] == "nextbundle" ) break;
			if ( words[0] == "blendfunc" ) blend = words[1..];
		}
		bool cuts = layer?.Any( x => x[0] == "alphafunc" ) == true;
		var blending = blend switch
		{
			["blend", ..] or ["gl_src_alpha", "gl_one_minus_src_alpha", ..] => Blending.Blend,
			["add", ..] or [_, "gl_one", ..] => Blending.Add,
			["filter", ..] or ["gl_dst_color", ..] or ["gl_zero", ..] => Blending.Darken,
			_ => cuts ? Blending.Cut : Blending.None
		};
		// Shiny doors show what's reflected first and themselves on top of that
		if ( blending == Blending.Blend && layers.IndexOf( layer ) > 0 && !says( "surfaceparm", "trans" ) ) blending = Blending.None;
		var (scrollU, scrollV) = (0f, 0f);
		foreach ( var words in layer ?? [] )
			if ( words is ["tcmod", "scroll", _, _, ..] ) (scrollU, scrollV) = (GameWorld.Number( words[2] ), GameWorld.Number( words[3] ));
		return new( name, picture, blending, says( "cull", "none" ) || says( "cull", "disable" ), layer?.Any( x => x[0] == "alphagen" && x.Contains( "vertex" ) ) == true && blending == Blending.Blend, says( "polygonoffset" ),
			says( "surfaceparm", "nodraw" ), sky, says( "surfaceparm", "water" ), scrollU, scrollV );
	}
}
