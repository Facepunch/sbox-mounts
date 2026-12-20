using System.Collections.Generic;
using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>IFileSource over the engine-provided, read-only filesystem for the MGS2 app (no disk paths).</summary>
internal sealed class SboxFileSource : IFileSource
{
	readonly BaseFileSystem _fs;
	public SboxFileSource( BaseFileSystem fs ) => _fs = fs;

	static string P( string rel ) => "/" + rel.TrimStart( '/' );

	public bool FileExists( string path ) => _fs.FileExists( P( path ) );
	public bool DirectoryExists( string path ) => _fs.DirectoryExists( P( path ) );
	public byte[] ReadAllBytes( string path ) => _fs.ReadAllBytes( P( path ) ).ToArray();

	// BaseFileSystem.FindFile returns paths relative to the searched folder.
	public IEnumerable<string> FindFiles( string folder, string pattern, bool recursive ) =>
		_fs.FindFile( P( folder ), pattern, recursive ).Select( f => folder.TrimEnd( '/' ) + "/" + f.TrimStart( '/' ) );
}
