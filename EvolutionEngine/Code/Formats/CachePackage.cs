using System;
using System.Buffers.Binary;
using System.Text;
using EvolutionEngine.Compression;

namespace EvolutionEngine.Formats;

/// <summary>A .toc file listing the entries of the .cache file beside it.</summary>
internal sealed class CachePackage : IDisposable
{
	const uint Magic = 0x1867C64E;
	const int EntrySize = 96;

	readonly record struct Entry( long Offset, int PackedSize, int Size );

	readonly Dictionary<string, Entry> _entries = new( StringComparer.Ordinal );
	readonly Stream _cache;

	/// <summary>In the order of their data, which makes reading many of them fast.</summary>
	public IEnumerable<string> Paths => _entries.OrderBy( x => x.Value.Offset ).Select( x => x.Key );

	public CachePackage( ReadOnlySpan<byte> toc, Stream cache )
	{
		_cache = cache;
		if ( toc.Length < 8 || BinaryPrimitives.ReadUInt32LittleEndian( toc ) != Magic ) throw new InvalidDataException( "Not a Warframe .toc file" );
		int version = BinaryPrimitives.ReadInt32LittleEndian( toc[4..] );
		if ( version != 20 ) throw new InvalidDataException( $"Unsupported .toc version {version}" );

		var folders = new List<string> { "/" };
		for ( toc = toc[8..]; toc.Length >= EntrySize; toc = toc[EntrySize..] )
		{
			long offset = BinaryPrimitives.ReadInt64LittleEndian( toc );
			int packedSize = BinaryPrimitives.ReadInt32LittleEndian( toc[16..] );
			int size = BinaryPrimitives.ReadInt32LittleEndian( toc[20..] );
			int parent = BinaryPrimitives.ReadInt32LittleEndian( toc[28..] );
			var name = toc[32..EntrySize];
			int end = name.IndexOf( (byte)0 );
			if ( end >= 0 ) name = name[..end];

			var path = folders[parent] + Encoding.UTF8.GetString( name );
			if ( offset < 0 ) folders.Add( path + "/" );
			// An updated file is appended, so the last entry with a path is the current one.
			else _entries[path] = new( offset, packedSize, size );
		}
	}

	public void Dispose()
	{
		lock ( _cache ) _cache.Dispose();
	}

	public bool Contains( string path ) => _entries.ContainsKey( path );

	/// <summary>Returns the entry's data, or an empty array when this package does not have it.</summary>
	public byte[] Read( string path )
	{
		if ( !_entries.TryGetValue( path, out var entry ) || entry.Size == 0 ) return [];
		var packed = new byte[entry.PackedSize];
		lock ( _cache )
		{
			_cache.Position = entry.Offset;
			_cache.ReadExactly( packed );
		}
		return entry.PackedSize == entry.Size ? packed : Unpack( packed, entry.Size );
	}

	static byte[] Unpack( ReadOnlySpan<byte> src, int size )
	{
		var output = new byte[size];
		if ( !TryReadBlockHeader( src, out _, out _ ) )
		{
			UnpackBlock( src, output );
			return output;
		}

		var dst = output.AsSpan();
		while ( !dst.IsEmpty )
		{
			if ( !TryReadBlockHeader( src, out int packedSize, out int blockSize ) || packedSize > src.Length - 8 || blockSize > dst.Length )
				throw new InvalidDataException( "Bad cache block" );
			UnpackBlock( src.Slice( 8, packedSize ), dst[..blockSize] );
			src = src[(8 + packedSize)..];
			dst = dst[blockSize..];
		}
		return output;
	}

	static bool TryReadBlockHeader( ReadOnlySpan<byte> src, out int packedSize, out int size )
	{
		packedSize = size = 0;
		if ( src.Length < 8 || src[0] != 0x80 || (src[7] & 15) != 1 ) return false;
		packedSize = (int)(BinaryPrimitives.ReadUInt32BigEndian( src ) >> 2 & 0xFFFFFF);
		size = (int)(BinaryPrimitives.ReadUInt32BigEndian( src[4..] ) >> 5 & 0xFFFFFF);
		return true;
	}

	static void UnpackBlock( ReadOnlySpan<byte> src, Span<byte> dst )
	{
		if ( src.Length == dst.Length ) src.CopyTo( dst );
		else if ( src[0] == 0x8C ) LzDecoder.Decode( src, dst );
		else Lzf.Decode( src, dst );
	}
}
