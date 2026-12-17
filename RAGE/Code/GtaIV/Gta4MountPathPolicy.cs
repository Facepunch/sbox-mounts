using System;
using System.IO;
using System.Linq;

namespace Gta4SBoxCompatibility.Mounting;

internal static class Gta4MountPathPolicy
{
	public static bool IsMapOrWorldPath( string relativePath )
	{
		if ( string.IsNullOrWhiteSpace( relativePath ) )
			return true;

		return relativePath.Split( new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries ).Any( segment =>
		{
			var name = Path.GetFileNameWithoutExtension( segment );
			return name.Equals( "map", StringComparison.OrdinalIgnoreCase ) ||
				name.Equals( "maps", StringComparison.OrdinalIgnoreCase ) ||
				name.Equals( "world", StringComparison.OrdinalIgnoreCase ) ||
				name.Equals( "worlds", StringComparison.OrdinalIgnoreCase );
		} );
	}

	public static bool IsMapResourceName( string path )
	{
		var extension = Path.GetExtension( path );
		return extension.Equals( ".ipl", StringComparison.OrdinalIgnoreCase ) ||
			extension.Equals( ".wpl", StringComparison.OrdinalIgnoreCase ) ||
			extension.Equals( ".xpl", StringComparison.OrdinalIgnoreCase ) ||
			extension.Equals( ".ymap", StringComparison.OrdinalIgnoreCase ) ||
			extension.Equals( ".img", StringComparison.OrdinalIgnoreCase ) ||
			extension.Equals( ".rpf", StringComparison.OrdinalIgnoreCase );
	}

	public static bool IsSafeRelativePath( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) || path.Contains( ':' ) )
			return false;

		var normalized = path.Replace( '\\', '/' );
		if ( normalized.StartsWith( "/", StringComparison.Ordinal ) )
			return false;
		return normalized.Split( '/' ).All( segment => segment.Length > 0 && segment != "." && segment != ".." );
	}
}
