using System;
using System.Globalization;

namespace EvolutionEngine.Formats;

/// <summary>A material's properties, including those it inherits.</summary>
internal sealed class MaterialData
{
	readonly record struct Property( string Value, string Folder );

	readonly Dictionary<string, Property> _properties = new( StringComparer.Ordinal );

	/// <param name="packages">Where materials inherit from.</param>
	/// <param name="path">The material's path.</param>
	/// <param name="ownText">Properties stored in the material's own H.Misc entry. Those in Packages.bin replace them.</param>
	public MaterialData( PackagesBin packages, string path, string ownText )
	{
		var chain = packages.Lineage( path );
		for ( int i = chain.Count - 1; i >= 0; i-- )
		{
			var folder = PackagesBin.FolderOf( chain[i] );
			if ( i == 0 ) Parse( ownText, folder );
			Parse( packages.ReadText( chain[i] ), folder );
		}
	}

	public string this[string key] => _properties.TryGetValue( key, out var property ) ? property.Value : null;

	public bool IsEnabled( string key ) => this[key] is { } value && value is not ("0" or "NONE" or "");

	/// <summary>The absolute path of a texture, or null when the slot is empty.</summary>
	public string TexturePath( string slot )
		=> _properties.TryGetValue( "TX:" + slot, out var property ) && property.Value.Length > 0 ? PackagesBin.ResolvePath( property.Folder, property.Value ) : null;

	/// <summary>Reads a number or a {r,g,b,a} list.</summary>
	public Vector4? Vector( string key )
	{
		if ( this[key] is not { } value ) return null;
		var numbers = new List<float>();
		foreach ( var part in value.Trim( '{', '}', ' ' ).Split( ',', StringSplitOptions.TrimEntries ) )
		{
			if ( !float.TryParse( part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number ) ) return null;
			numbers.Add( number );
		}
		return numbers.Count switch
		{
			1 => new Vector4( numbers[0], numbers[0], numbers[0], 1 ),
			3 => new Vector4( numbers[0], numbers[1], numbers[2], 1 ),
			4 => new Vector4( numbers[0], numbers[1], numbers[2], numbers[3] ),
			_ => null
		};
	}

	void Parse( string text, string folder )
	{
		var lines = text.Split( '\n' );
		for ( int i = 0; i < lines.Length; i++ )
		{
			int separator = lines[i].IndexOf( '=' );
			if ( separator < 0 ) continue;
			var key = lines[i][..separator].Trim();
			var value = lines[i][(separator + 1)..];

			// A value in braces can span lines.
			int depth = Depth( value );
			while ( depth > 0 && i + 1 < lines.Length )
			{
				value += "\n" + lines[++i];
				depth += Depth( lines[i] );
			}
			_properties[key] = new( value.Trim(), folder );
		}
	}

	static int Depth( string text ) => text.Count( x => x == '{' ) - text.Count( x => x == '}' );
}
