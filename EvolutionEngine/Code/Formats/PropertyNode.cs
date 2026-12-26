using System;
using System.Globalization;

namespace EvolutionEngine.Formats;

/// <summary>A property from Packages.bin: a value, or a block of properties. The elements of a list have no name.</summary>
internal sealed class PropertyNode( string name, string value )
{
	public string Name => name;
	public string Value => value;
	public List<PropertyNode> Children { get; } = [];

	/// <summary>The first property with this name, or null.</summary>
	public PropertyNode this[string child] => Children.FirstOrDefault( x => x.Name == child );

	/// <summary>The value as a number, or null when it is a range, a reference or absent.</summary>
	public float? Number => float.TryParse( Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number ) ? number : null;

	/// <summary>The value as a range such as {1,2}, or null when it is something else.</summary>
	public (float Min, float Max)? Range
	{
		get
		{
			if ( Value?.Trim( '{', '}' ).Split( ',' ) is not { Length: 2 } parts ) return null;
			return float.TryParse( parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float min ) && float.TryParse( parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float max ) ? (min, max) : null;
		}
	}

	/// <summary>All properties below this one, in the order of the text.</summary>
	public IEnumerable<PropertyNode> Descendants => Children.SelectMany( x => x.Descendants.Prepend( x ) );

	/// <summary>Whether a value is not absent or an empty text.</summary>
	public static bool IsSet( string value ) => !string.IsNullOrEmpty( value ) && value is not ("\"\"" or "{" or "{}");

	/// <summary>Reads Key=Value lines, where a value of { opens a block that a } line closes.</summary>
	public static PropertyNode Parse( string text )
	{
		var root = new PropertyNode( null, null );
		var open = new Stack<PropertyNode>( [root] );
		foreach ( var source in text.Split( '\n' ) )
		{
			var line = source.Trim().TrimEnd( ',' );
			if ( line.Length == 0 ) continue;
			if ( line == "}" )
			{
				if ( open.Count > 1 ) open.Pop();
				continue;
			}
			int separator = line.IndexOf( '=' );
			var node = new PropertyNode( separator < 0 ? null : line[..separator], line[(separator + 1)..] );
			open.Peek().Children.Add( node );
			if ( node.Value == "{" ) open.Push( node );
		}
		return root;
	}
}
