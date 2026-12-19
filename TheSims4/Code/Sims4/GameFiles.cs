using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TheSims4;

/// <summary>Random access to the game installation, package-relative paths with '/' separators.
/// Implemented by a physical-directory adapter (harness/fallback) and a Steam BaseFileSystem adapter (mount glue).</summary>
public interface IGameFiles
{
	bool Exists( string relativePath );
	byte[] ReadAllBytes( string relativePath );
	Stream Open( string relativePath );
	/// <summary>All *.package relative paths passing the mount enumeration rules.</summary>
	IEnumerable<string> EnumeratePackages();
}

/// <summary>Package enumeration rules shared by every adapter: *.package only, no "-cracked"
/// path segment, delta builds first (patch content wins, and some resources exist only in delta packages).</summary>
public static class PackageEnumeration
{
	public static bool IsGamePackage( string relativePath )
	{
		var path = relativePath.Replace( '\\', '/' );
		if ( !path.EndsWith( ".package", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var segment in path.Split( '/' ) )
			if ( segment.Contains( "-cracked", StringComparison.OrdinalIgnoreCase ) ) return false;
		return true;
	}

	/// Delta (patch) packages first: in a patched install some resources exist only there,
	/// and delta entries override full-build entries for the same key.
	public static IEnumerable<string> Filter( IEnumerable<string> paths ) => paths
		.Select( p => p.Replace( '\\', '/' ) )
		.Where( IsGamePackage )
		.OrderBy( p => p.Contains( "DeltaBuild", StringComparison.OrdinalIgnoreCase ) ? 0 : 1 )
		.ThenBy( p => p, StringComparer.OrdinalIgnoreCase );
}

