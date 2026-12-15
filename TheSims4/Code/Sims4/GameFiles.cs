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
/// path segment, no *DeltaBuild* files (delta builds shadow full builds).</summary>
public static class PackageEnumeration
{
	public static bool IsGamePackage( string relativePath )
	{
		var path = relativePath.Replace( '\\', '/' );
		if ( !path.EndsWith( ".package", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var segment in path.Split( '/' ) )
			if ( segment.Contains( "-cracked", StringComparison.OrdinalIgnoreCase ) ) return false;
		var name = path[( path.LastIndexOf( '/' ) + 1 )..];
		if ( name.Contains( "DeltaBuild", StringComparison.OrdinalIgnoreCase ) ) return false;
		return true;
	}

	public static IEnumerable<string> Filter( IEnumerable<string> paths ) => paths
		.Select( p => p.Replace( '\\', '/' ) )
		.Where( IsGamePackage )
		.OrderBy( p => p, StringComparer.OrdinalIgnoreCase );
}

/// <summary>Physical install directory adapter (headless harness and EA-path fallback).</summary>
public sealed class PhysicalGameFiles( string rootDirectory ) : IGameFiles
{
	public string RootDirectory { get; } = rootDirectory;

	string FullPath( string relativePath ) => Path.Combine( RootDirectory, relativePath.Replace( '/', Path.DirectorySeparatorChar ) );

	public bool Exists( string relativePath ) => File.Exists( FullPath( relativePath ) );

	public byte[] ReadAllBytes( string relativePath ) => File.ReadAllBytes( FullPath( relativePath ) );

	public Stream Open( string relativePath ) => new FileStream( FullPath( relativePath ), FileMode.Open, FileAccess.Read, FileShare.Read );

	public IEnumerable<string> EnumeratePackages()
	{
		if ( !System.IO.Directory.Exists( RootDirectory ) ) return Enumerable.Empty<string>();
		return PackageEnumeration.Filter( System.IO.Directory.EnumerateFiles( RootDirectory, "*.package", SearchOption.AllDirectories )
			.Select( f => Path.GetRelativePath( RootDirectory, f ) ) );
	}
}
