using System;

namespace Source1;

internal interface IContentArchive : IDisposable
{
	IEnumerable<string> GetFilePaths();
	(uint Crc, long Length)? GetChecksum( string path ) => null;
	Stream OpenFile( string path );
	Stream OpenFileHeader( string path, int length ) => OpenFile( path );
}
