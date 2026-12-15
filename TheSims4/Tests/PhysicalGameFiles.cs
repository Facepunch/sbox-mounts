using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TheSims4;

/// <summary>Physical install directory adapter (headless harness only; s&box game code cannot use System.IO.File).</summary>
public sealed class PhysicalGameFiles( string rootDirectory ) : IGameFiles
{
	public string RootDirectory { get; } = rootDirectory;

	string FullPath( string relativePath ) => Path.Combine( RootDirectory, relativePath.Replace( '/', Path.DirectorySeparatorChar ) );

	public bool Exists( string relativePath ) => File.Exists( FullPath( relativePath ) );

	public byte[] ReadAllBytes( string relativePath ) => File.ReadAllBytes( FullPath( relativePath ) );

	public Stream Open( string relativePath ) => new FileStream( FullPath( relativePath ), FileMode.Open, FileAccess.Read, FileShare.Read );

	public IEnumerable<string> EnumeratePackages()
	{
		if ( !Directory.Exists( RootDirectory ) ) return Enumerable.Empty<string>();
		return PackageEnumeration.Filter( Directory.EnumerateFiles( RootDirectory, "*.package", SearchOption.AllDirectories )
			.Select( f => Path.GetRelativePath( RootDirectory, f ) ) );
	}
}
