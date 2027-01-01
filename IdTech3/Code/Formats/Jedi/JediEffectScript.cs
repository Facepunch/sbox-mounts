using System.Globalization;
using System.Text.RegularExpressions;

namespace IdTech3.jedi;

/// <summary>Raven EFX block/list syntax. Unknown primitives and properties remain available for diagnostics.</summary>
public sealed class JediEffectNode
{
	public string Kind
	{
		get; init;
	}
	public Dictionary<string, string[]> Values { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, JediEffectNode> Curves { get; } = new( StringComparer.OrdinalIgnoreCase );
	public string[] Get( string key ) => Values.GetValueOrDefault( key ) ?? [];
	public JediEffectNode Curve( string key ) => Curves.GetValueOrDefault( key );
	public float[] Numbers( string key ) => Get( key ).Select( s => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n ) && float.IsFinite( n ) ? n : 0 ).ToArray();
	public float Sample( string key, float fallback = 0 )
	{
		var n = Numbers( key );
		return n.Length == 0 ? fallback : n.Length == 1 ? n[0] : Game.Random.Float( Math.Min( n[0], n[1] ), Math.Max( n[0], n[1] ) );
	}
	public Vector3 Vector( string key, Vector3 fallback = default )
	{
		var n = Numbers( key );
		if ( n.Length < 3 )
			return fallback;
		return n.Length < 6 ? new Vector3( n[0], n[1], n[2] ) : new Vector3( Range( n[0], n[3] ), Range( n[1], n[4] ), Range( n[2], n[5] ) );
	}
	private static float Range( float a, float b ) => Game.Random.Float( Math.Min( a, b ), Math.Max( a, b ) );
}

public sealed record JediEffectDefinition( string Source, JediEffectNode[] Primitives, float RepeatDelay );

public static class JediEffectScript
{
	private sealed record Token( string Text, int Line );
	public static JediEffectDefinition Parse( string text, string source = "effect" )
	{
		if ( text == null || text.Length > 1024 * 1024 )
			throw new InvalidDataException( source + ": invalid EFX length" );
		var tokens = new List<Token>();
		int line = 0;
		foreach ( Match m in Regex.Matches( text, "//[^\\r\\n]*|/\\*[\\s\\S]*?\\*/|\"[^\"]*\"|[{}\\[\\]]|[^\\s{}\\[\\]]+|\\r?\\n" ) )
		{
			if ( m.Value.StartsWith( "//" ) || m.Value.StartsWith( "/*" ) )
			{
				line += m.Value.Count( c => c == '\n' );
				continue;
			}
			if ( m.Value.Contains( '\n' ) )
			{
				line++;
				continue;
			}
			tokens.Add( new( m.Value.Trim( '"' ), line ) );
		}
		int index = 0;
		void Expect( string value )
		{
			if ( index >= tokens.Count || tokens[index++].Text != value )
				throw new InvalidDataException( source + ": expected " + value );
		}
		JediEffectNode Block( string kind, int depth )
		{
			if ( depth > 8 )
				throw new InvalidDataException( source + ": nested EFX too deep" );
			Expect( "{" );
			var node = new JediEffectNode { Kind = kind.ToLowerInvariant() };
			while ( index < tokens.Count && tokens[index].Text != "}" )
			{
				var key = tokens[index++];
				if ( index < tokens.Count && tokens[index].Text == "{" )
					node.Curves[key.Text] = Block( key.Text, depth + 1 );
				else if ( index < tokens.Count && tokens[index].Text == "[" )
				{
					index++;
					var values = new List<string>();
					while ( index < tokens.Count && tokens[index].Text != "]" )
						values.Add( tokens[index++].Text );
					Expect( "]" );
					node.Values[key.Text] = values.ToArray();
				}
				else
				{
					var values = new List<string>();
					while ( index < tokens.Count && tokens[index].Line == key.Line && tokens[index].Text is not "}" and not "{" )
						values.Add( tokens[index++].Text );
					node.Values[key.Text] = values.ToArray();
				}
			}
			Expect( "}" );
			return node;
		}
		var primitives = new List<JediEffectNode>();
		float repeat = 300;
		while ( index < tokens.Count )
		{
			var name = tokens[index++];
			if ( index < tokens.Count && tokens[index].Text == "{" )
				primitives.Add( Block( name.Text, 0 ) );
			else
			{
				if ( name.Text.Equals( "repeatDelay", StringComparison.OrdinalIgnoreCase ) && index < tokens.Count && float.TryParse( tokens[index].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number ) )
					repeat = number;
				while ( index < tokens.Count && tokens[index].Line == name.Line )
					index++;
			}
		}
		return new( source, primitives.ToArray(), repeat / 1000f );
	}
}
