using System;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount
{
	// Each WAD is compressed as one entry. Group nearby lump reads without
	// keeping every WAD expanded, or caching the engine's textures ourselves.
	const int WadBudget = 40 * 1024 * 1024;
	readonly List<(string Path, byte[] Data)> wadCache = new();
	int wadBytes;

	Stream OpenWadStream( string path )
	{
		lock ( wadCache )
		{
			for ( int i = wadCache.Count - 1; i >= 0; i-- )
			{
				var item = wadCache[i];
				if ( item.Path != path ) continue;
				if ( i != wadCache.Count - 1 )
				{
					wadCache.RemoveAt( i );
					wadCache.Add( item );
				}
				return new MemoryStream( item.Data, writable: false );
			}

			var data = ReadContent( path );
			if ( data.Length <= WadBudget )
			{
				while ( wadBytes + data.Length > WadBudget )
				{
					wadBytes -= wadCache[0].Data.Length;
					wadCache.RemoveAt( 0 );
				}
				wadCache.Add( (path, data) );
				wadBytes += data.Length;
			}
			return new MemoryStream( data, writable: false );
		}
	}
}
