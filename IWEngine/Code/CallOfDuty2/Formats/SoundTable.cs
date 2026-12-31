using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>One of the recordings that a sound can be.</summary>
public sealed record SoundVariant( string File, float MinVolume, float MaxVolume, float MinPitch, float MaxPitch, float MinDistance, float MaxDistance, string Channel, bool Looping, string Second, string Maps )
{
	/// <summary>Whether a map has it. Tables name the maps, or with a mark in front all those that don't.</summary>
	public bool IsOn( string map )
	{
		if ( Maps is null ) return true;
		bool listed = Maps.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).Select( x => x.TrimStart( '!' ) ).Any( x => x.Equals( map, StringComparison.OrdinalIgnoreCase ) || x.Equals( "all_mp", StringComparison.OrdinalIgnoreCase ) );
		return listed != Maps.Contains( '!' );
	}
}

/// <summary>Reads the tables that give names to recordings.</summary>
public static class SoundTable
{
	const float UsualMin = 120, UsualMax = 1500;

	/// <summary>A table as rows of cells.</summary>
	public static IEnumerable<string[]> Rows( string text ) => text.Split( '\n' ).Select( x => x.TrimEnd( '\r' ).Split( ',' ) );

	public static IEnumerable<(string Name, SoundVariant Variant)> Read( string text )
	{
		Dictionary<string, int> columns = null;
		foreach ( var row in Rows( text ) )
		{
			if ( row[0].Length == 0 || row[0][0] is '#' or '"' ) continue;
			if ( columns is null )
			{
				if ( !row[0].Equals( "name", StringComparison.OrdinalIgnoreCase ) ) continue;
				columns = new( StringComparer.OrdinalIgnoreCase );
				for ( int i = 0; i < row.Length; i++ ) columns.TryAdd( row[i].Trim(), i );
				continue;
			}
			string cell( string name ) => columns.TryGetValue( name, out int at ) && at < row.Length && row[at].Trim() is { Length: > 0 } value ? value : null;
			if ( cell( "file" ) is not { } file ) continue;
			float low( string name, float otherwise ) => GameWorld.Number( cell( name + "_min" ), otherwise );
			float high( string name, float least ) => GameWorld.Number( cell( name + "_max" ), least );
			float volume = low( "vol", 1 ), pitch = low( "pitch", 1 ), near = low( "dist", UsualMin );
			yield return (row[0].Trim(), new( file.Replace( '\\', '/' ).ToLowerInvariant(), volume, MathF.Max( volume, high( "vol", volume ) ), pitch, MathF.Max( pitch, high( "pitch", pitch ) ), near,
				cell( "dist_max" ) is null ? MathF.Max( UsualMax, near + 1 ) : high( "dist", UsualMax ), cell( "channel" ) ?? "auto", cell( "loop" )?.StartsWith( "loop", StringComparison.OrdinalIgnoreCase ) == true, cell( "secondaryaliasname" ), cell( "loadspec" ) ));
		}
	}
}
