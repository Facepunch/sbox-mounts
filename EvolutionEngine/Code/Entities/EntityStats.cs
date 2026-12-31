using System;
using System.Globalization;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>An object's numbers. Values it sets itself come before those it inherits.</summary>
internal sealed class EntityStats
{
	readonly string _path;
	readonly string[] _lines;

	public EntityStats( PackagesBin packages, string path )
	{
		if ( !packages.Contains( path ) ) throw new InvalidDataException( $"The game has no {path}" );
		_path = path;
		_lines = string.Join( '\n', packages.Lineage( path ).Select( packages.ReadText ) ).Split( '\n' );
	}

	public float Number( string key )
	{
		foreach ( var line in _lines )
		{
			int separator = line.IndexOf( '=' );
			if ( separator > 0 && line[..separator].Trim() == key && float.TryParse( line[(separator + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) )
				return value;
		}
		throw new InvalidDataException( $"{_path} has no {key}" );
	}
}
