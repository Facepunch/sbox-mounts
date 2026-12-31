using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

/// <summary>
/// Read-only access to the install, by forward-slash paths relative to its root.
/// In s&amp;box this wraps the mount's BaseFileSystem (the sandbox forbids System.IO.File/Directory);
/// tests wrap the disk.
/// </summary>
public interface IFileSource
{
	bool FileExists( string path );
	bool DirectoryExists( string path );
	byte[] ReadAllBytes( string path );

	/// <summary>Files under <paramref name="folder"/> matching <paramref name="pattern"/>, as paths relative to the install root.</summary>
	IEnumerable<string> FindFiles( string folder, string pattern, bool recursive );
}
