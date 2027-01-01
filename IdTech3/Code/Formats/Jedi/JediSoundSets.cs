using System.Globalization;

namespace IdTech3.jedi;

public enum JediSoundSetKind
{
	General, Local, Brush
}
public sealed class JediSoundSet
{
	public string Name
	{
		get; init;
	}
	public JediSoundSetKind Kind
	{
		get; init;
	}
	public string Loop
	{
		get; set;
	}
	public List<string> Waves { get; } = new();
	public float MinDelay { get; set; } = 10;
	public float MaxDelay { get; set; } = 25;
	public float MinVolume { get; set; } = 1;
	public float MaxVolume { get; set; } = 1;
	public float Radius { get; set; } = 250;
	public string Stage( int index ) => Waves.ElementAtOrDefault( index );
}

/// <summary>Raven sound/sound.txt is line-based; semicolon lines are comments, not shader-script blocks.</summary>
public static class JediSoundSets
{
	public static Dictionary<string, JediSoundSet> Parse( string text )
	{
		var sets = new Dictionary<string, JediSoundSet>( StringComparer.OrdinalIgnoreCase );
		JediSoundSet current = null;
		foreach ( string raw in text.Split( new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries ) )
		{
			var line = raw.Split( ';' )[0];
			int comment = line.IndexOf( "//", StringComparison.Ordinal );
			if ( comment >= 0 )
				line = line[..comment];
			var args = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries ).Select( a => a.Trim( '"' ) ).ToArray();
			if ( args.Length == 0 )
				continue;
			string key = args[0].ToLowerInvariant();
			if ( key is "generalset" or "localset" or "bmodelset" )
			{
				current = args.Length < 2 ? null : new JediSoundSet { Name = args[1], Kind = key == "generalset" ? JediSoundSetKind.General : key == "localset" ? JediSoundSetKind.Local : JediSoundSetKind.Brush };
				if ( current != null )
					sets[current.Name] = current;
				continue;
			}
			if ( current == null )
				continue;
			float Number( int i, float fallback ) => i < args.Length && float.TryParse( args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) && float.IsFinite( value ) ? value : fallback;
			switch ( key )
			{
				case "loopedwave" when args.Length > 1:
					current.Loop = Wave( args[1] );
					break;
				case "subwaves" when args.Length > 2:
					current.Waves.Clear();
					foreach ( var name in args.Skip( 2 ).Take( 8 ) )
						current.Waves.Add( Wave( args[1] + "/" + name ) );
					break;
				case "timebetweenwaves":
					float a = MathF.Max( 0, Number( 1, 10 ) ), b = MathF.Max( 0, Number( 2, 25 ) );
					current.MinDelay = MathF.Min( a, b );
					current.MaxDelay = MathF.Max( a, b );
					break;
				case "volrange":
					float lo = Math.Clamp( Number( 1, 255 ) / 255, 0, 1 ), hi = Math.Clamp( Number( 2, 255 ) / 255, 0, 1 );
					current.MinVolume = MathF.Min( lo, hi );
					current.MaxVolume = MathF.Max( lo, hi );
					break;
				case "radius":
					current.Radius = Number( 1, 250 );
					break;
			}
		}
		return sets;
	}
	private static string Wave( string name ) => "sound/" + name.TrimStart( '/' ) + ".wav";
}
