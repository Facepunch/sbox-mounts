using System.Text.RegularExpressions;
using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>What a map's own scripts put in it: fog, colours, smoke and birds, and the sounds of the place.</summary>
sealed partial class MapScript
{
	/// <param name="Repeat">After how many seconds it starts again, or 0 if it goes on by itself.</param>
	public readonly record struct Effect( string Name, Transform At, float Repeat );
	/// <param name="Start">Where it begins.</param>
	/// <param name="Half">How far behind that half of everything is hidden.</param>
	/// <param name="Most">How much of what is furthest away it hides.</param>
	/// <param name="Sun">Its colour towards the sun, and where that is, for maps that have one.</param>
	public readonly record struct Haze( float Start, float Half, Color Color, float Most, (Color Color, Vector3 Way)? Sun );

	public Haze? Fog { get; private init; }
	/// <summary>The name of the file with its colours.</summary>
	public string Vision { get; private init; }
	/// <summary>The sound that is everywhere.</summary>
	public string Ambience { get; private init; }
	public Effect[] Effects { get; private init; } = [];
	public (string Name, Vector3 At)[] Sounds { get; private init; } = [];

	const string Number = @"\s*(-?[\d.]+(?:\s*/\s*[\d.]+)?)\s*";

	public static MapScript Read( ZoneAssets assets, string zone )
	{
		var main = Plain( assets.ReadFile( $"maps/mp/{zone}.gsc" ) );
		// What the artists saved is run last
		var art = main + Plain( assets.ReadFile( $"maps/createart/{zone}_art.gsc" ) );
		var fogs = Regex.Matches( art, $@"setExpFog\s*\({Number},{Number},{Number},{Number},{Number}(?:,{Number})?(?:,{Number},{Number},{Number},{Number},\s*\({Number},{Number},{Number}\))?", RegexOptions.IgnoreCase );
		var names = Regex.Matches( Plain( assets.ReadFile( $"maps/mp/{zone}_fx.gsc" ) ), "_effect\\s*\\[\\s*\"([^\"]+)\"\\s*\\]\\s*=\\s*loadfx\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase )
			.GroupBy( x => x.Groups[1].Value, StringComparer.OrdinalIgnoreCase ).ToDictionary( x => x.Key, x => x.Last().Groups[2].Value, StringComparer.OrdinalIgnoreCase );
		var effects = new List<Effect>();
		var sounds = new List<(string, Vector3)>();
		// Each thing begins with a call that makes it, and then come its values
		foreach ( System.Text.RegularExpressions.Match thing in Regex.Matches( Plain( assets.ReadFile( $"maps/createfx/{zone}_fx.gsc" ) ), @"create(\w+)\s*\(([^)]*)\)\s*;(.*?)(?=create\w+\s*\(|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase ) )
		{
			var values = Regex.Matches( thing.Groups[3].Value, "\\.v\\s*\\[\\s*\"(\\w+)\"\\s*\\]\\s*=\\s*([^;]+);" ).GroupBy( x => x.Groups[1].Value ).ToDictionary( x => x.Key, x => x.Last().Groups[2].Value.Trim() );
			if ( !values.TryGetValue( "origin", out var origin ) ) continue;
			var at = PlaceOf( origin );
			if ( values.TryGetValue( "soundalias", out var sound ) && sound.Trim( '"' ) is { Length: > 0 } alias && alias != "nil" ) sounds.Add( (alias, at) );
			var id = values.GetValueOrDefault( "fxid" )?.Trim( '"' ) ?? thing.Groups[2].Value.Trim( ' ', '"' );
			if ( !names.TryGetValue( id, out var effect ) || thing.Groups[1].Value.Contains( "exploder", StringComparison.OrdinalIgnoreCase ) || values.GetValueOrDefault( "type" ) == "\"exploder\"" ) continue;
			var turn = PlaceOf( values.GetValueOrDefault( "angles" ) ?? "( 270, 0, 0 )" );
			bool loops = thing.Groups[1].Value.StartsWith( "Loop", StringComparison.OrdinalIgnoreCase );
			effects.Add( new( effect, new Transform( at, new Angles( turn.x, turn.y, turn.z ).ToRotation() ), loops ? MathF.Max( 0.1f, (values.GetValueOrDefault( "delay" ) ?? "1").ToFloat( 1 ) ) : 0 ) );
		}
		return new()
		{
			Fog = fogs.Count == 0 ? null : new( Value( fogs[^1], 1 ), Value( fogs[^1], 2 ), new Color( Value( fogs[^1], 3 ), Value( fogs[^1], 4 ), Value( fogs[^1], 5 ) ), fogs[^1].Groups[6].Success ? Value( fogs[^1], 6 ) : 1,
				fogs[^1].Groups[13].Success ? (new Color( Value( fogs[^1], 8 ), Value( fogs[^1], 9 ), Value( fogs[^1], 10 ) ), new Vector3( Value( fogs[^1], 11 ), Value( fogs[^1], 12 ), Value( fogs[^1], 13 ) )) : null ),
			Vision = Regex.Matches( art, "VisionSetNaked\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase ).LastOrDefault()?.Groups[1].Value,
			Ambience = Regex.Matches( main, "ambientPlay\\s*\\(\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase ).LastOrDefault()?.Groups[1].Value,
			Effects = effects.ToArray(),
			Sounds = sounds.ToArray()
		};
	}

	/// <summary>A script without its comments, or nothing.</summary>
	static string Plain( string text ) => text is null ? "" : Regex.Replace( Regex.Replace( text, @"/\*.*?\*/", "", RegexOptions.Singleline ), "//[^\n]*", "" );

	/// <summary>Some are written as one number divided by another.</summary>
	static float Value( System.Text.RegularExpressions.Match match, int group )
	{
		var parts = match.Groups[group].Value.Split( '/' );
		return parts.Length == 2 ? parts[0].Trim().ToFloat() / MathF.Max( 0.001f, parts[1].Trim().ToFloat( 1 ) ) : parts[0].ToFloat();
	}

	static Vector3 PlaceOf( string text )
	{
		var parts = text.Trim( '(', ')', ' ' ).Split( ',' );
		return parts.Length < 3 ? Vector3.Zero : new( parts[0].Trim().ToFloat(), parts[1].Trim().ToFloat(), parts[2].Trim().ToFloat() );
	}
}
