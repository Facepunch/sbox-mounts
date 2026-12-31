using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IWEngine.CallOfDuty.Formats;

/// <summary>A list of names and values, which is how the game describes its weapons and vehicles.</summary>
public abstract class ValueFile
{
	readonly Dictionary<string, string> _values = new( StringComparer.OrdinalIgnoreCase );

	public string Name { get; }

	/// <param name="mark">What the file begins with.</param>
	protected ValueFile( string name, byte[] file, string mark )
	{
		Name = name;
		var parts = Encoding.Latin1.GetString( file ).Split( '\\' );
		if ( parts[0].Trim() != mark ) throw new InvalidDataException( $"{name} doesn't begin with {mark}" );
		for ( int i = 1; i + 1 < parts.Length; i += 2 ) _values[parts[i]] = parts[i + 1].Trim();
	}

	/// <summary>A value, or null when there's nothing.</summary>
	public string this[string name] => _values.GetValueOrDefault( name ) is { Length: > 0 } value ? value : null;
	public float Number( string name, float otherwise = 0 ) => GameWorld.Number( this[name], otherwise );
	public int Count( string name ) => (int)Number( name );
	public bool Is( string name ) => Number( name ) != 0;
}
