using TheSims4;
using TheSims4.Dbpf;

namespace TheSims4;

/// <summary>IGameFiles over a Steam BaseFileSystem (installed s&box 26.x API:
/// OpenRead + FindFile("", "*", true) as used by the Quake mount). File list cached once.</summary>
public sealed class SteamGameFiles( BaseFileSystem fileSystem ) : IGameFiles
{
	List<string> _allFiles;

	List<string> AllFiles => _allFiles ??= fileSystem.FindFile( "", "*", true )
		.Select( p => p.Replace( '\\', '/' ) )
		.ToList();

	public bool Exists( string relativePath ) => AllFiles.Contains( relativePath.Replace( '\\', '/' ) );

	public byte[] ReadAllBytes( string relativePath )
	{
		using var stream = Open( relativePath );
		using var ms = new MemoryStream();
		stream.CopyTo( ms );
		return ms.ToArray();
	}

	public Stream Open( string relativePath ) => fileSystem.OpenRead( relativePath.Replace( '\\', '/' ) );

	public IEnumerable<string> EnumeratePackages() => PackageEnumeration.Filter( AllFiles );
}
