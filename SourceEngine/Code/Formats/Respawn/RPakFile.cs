using System;
using System.Buffers.Binary;
using System.Text;
using Source1.Oodle;

namespace Source1;

/// <summary>
/// A decompressed Respawn RPak (version 7 for Titanfall 2, version 8 for Apex Legends).
/// Assets point into "pages" by (page index, offset) pairs.
/// Paths are relative to the game's filesystem with '/' separators.
/// </summary>
internal sealed class RPakFile
{
	private const int HeaderSizeV7 = 0x58;
	private const int HeaderSizeV8 = 0x80;
	private const int AssetSizeV7 = 0x48;
	private const int AssetSizeV8 = 0x50;

	public readonly record struct PagePtr( int Index, int Offset )
	{
		public bool IsValid => Index >= 0 && Offset >= 0;
	}

	public readonly record struct Asset( ulong Guid, uint Type, int Version, PagePtr Header, PagePtr Cpu, long StarpakOffset, int HeaderSize, long OptStarpakOffset = -1 )
	{
		public int StarpakIndex => StarpakOffset == -1 ? -1 : (int)(StarpakOffset & 0xFFF);
		public long StarpakDataOffset => StarpakOffset & ~0xFFFL;
		public int OptStarpakIndex => OptStarpakOffset == -1 ? -1 : (int)(OptStarpakOffset & 0xFFF);
		public long OptStarpakDataOffset => OptStarpakOffset & ~0xFFFL;
	}

	public static uint FourCC( string text ) => BinaryPrimitives.ReadUInt32LittleEndian( Encoding.ASCII.GetBytes( text ) );

	public string Path { get; }
	public int Version { get; }
	public string[] StarPaks { get; }
	public string[] OptStarPaks { get; }
	public Asset[] Assets { get; }
	public long Size => _data.Length;
	private readonly byte[] _data;
	private readonly int[] _pages;
	private readonly int[] _pageSizes;

	/// <summary>Reads and decompresses a pak file, returning it with trailing padding.</summary>
	private static byte[] Load( BaseFileSystem fileSystem, string path )
	{
		byte[] file;
		long length;
		using ( var stream = fileSystem.OpenRead( path ) )
		{
			length = stream.Length;
			file = new byte[length + RTechDecompressor.Padding];
			stream.ReadExactly( file.AsSpan( 0, (int)length ) );
		}

		if ( length < HeaderSizeV7 )
			throw new InvalidDataException( $"{path}: truncated RPak header." );

		var magic = BinaryPrimitives.ReadUInt32LittleEndian( file );
		if ( magic != FourCC( "RPak" ) )
			throw new InvalidDataException( $"{path}: not an RPak." );

		var version = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( 4 ) );
		if ( version is not (7 or 8) )
			throw new InvalidDataException( $"{path}: unsupported RPak version {version}." );

		var headerSize = version == 8 ? HeaderSizeV8 : HeaderSizeV7;
		if ( length < headerSize )
			throw new InvalidDataException( $"{path}: truncated RPak v{version} header." );

		var flags = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( 6 ) );
		var decompressedSize = BinaryPrimitives.ReadInt64LittleEndian( file.AsSpan( version == 8 ? 0x30 : 0x28 ) );

		if ( (flags & 0x200) != 0 )
		{
			var data = new byte[decompressedSize + RTechDecompressor.Padding];
			file.AsSpan( 0, headerSize ).CopyTo( data );
			OodleDecompressor.Decompress( file.AsSpan( headerSize, (int)(length - headerSize) ), data, headerSize, (int)(decompressedSize - headerSize) );
			return data;
		}
		if ( (flags & 0x100) != 0 )
		{
			var data = RTechDecompressor.Decompress( file, length, headerSize );
			if ( data.Length - RTechDecompressor.Padding != decompressedSize )
				throw new InvalidDataException( $"{path}: decompressed size mismatch." );
			return data;
		}
		return file;
	}

	public RPakFile( BaseFileSystem fileSystem, string path )
	{
		Path = path;
		var top = Load( fileSystem, path );
		var span = top.AsSpan();
		int U16( int offset ) => BinaryPrimitives.ReadUInt16LittleEndian( top.AsSpan( offset ) );
		int I32( int offset ) => BinaryPrimitives.ReadInt32LittleEndian( top.AsSpan( offset ) );

		Version = U16( 4 );
		var isV8 = Version == 8;
		var headerSize = isV8 ? HeaderSizeV8 : HeaderSizeV7;
		var assetSize = isV8 ? AssetSizeV8 : AssetSizeV7;

		var decompressedSize = BinaryPrimitives.ReadInt64LittleEndian( span[(isV8 ? 0x30 : 0x28)..] );
		var streamingSize = U16( isV8 ? 0x48 : 0x38 );
		var optStreamingSize = isV8 ? U16( 0x4A ) : 0;
		var segments = U16( isV8 ? 0x4C : 0x3A );
		var pages = U16( isV8 ? 0x4E : 0x3C );
		var patchCount = U16( isV8 ? 0x50 : 0x3E );
		var pointers = I32( isV8 ? 0x54 : 0x40 );
		var assets = I32( isV8 ? 0x58 : 0x44 );
		var guidRefs = I32( isV8 ? 0x5C : 0x48 );
		var dependencies = I32( isV8 ? 0x60 : 0x4C );
		var externalRefs = I32( isV8 ? 0x64 : 0x50 );
		var externalSize = I32( isV8 ? 0x68 : 0x54 );
		var unk74 = isV8 ? I32( 0x74 ) : 0;
		var unk78 = isV8 ? I32( 0x78 ) : 0;

		var offset = headerSize;
		int patchStreamSize = 0, firstPage = 0;
		var patchLevels = Array.Empty<int>();
		if ( patchCount > 0 )
		{
			patchStreamSize = I32( offset );
			firstPage = I32( offset + 4 );
			offset += 8 + patchCount * 16;
			patchLevels = Enumerable.Range( 0, patchCount ).Select( i => U16( offset + i * 2 ) ).ToArray();
			offset += patchCount * 2;
		}
		StarPaks = Encoding.UTF8.GetString( span.Slice( offset, streamingSize ) )
			.Split( '\0', StringSplitOptions.RemoveEmptyEntries )
			.Select( name => name.Replace( '\\', '/' ) ).ToArray();
		offset += streamingSize;
		OptStarPaks = optStreamingSize > 0
			? Encoding.UTF8.GetString( span.Slice( offset, optStreamingSize ) )
				.Split( '\0', StringSplitOptions.RemoveEmptyEntries )
				.Select( name => name.Replace( '\\', '/' ) ).ToArray()
			: [];
		offset += optStreamingSize;
		offset += segments * 16;
		var pageHeaders = offset;
		offset += pages * 12;
		offset += pointers * 8;
		var assetTable = offset;
		offset += assets * assetSize;
		offset += guidRefs * 8 + dependencies * 4;
		if ( externalRefs != 0 )
			offset += externalRefs * 4 + externalSize;
		offset += unk74 + unk78;
		var nonPaged = offset;
		_pageSizes = Enumerable.Range( 0, pages ).Select( i => I32( pageHeaders + i * 12 + 8 ) ).ToArray();

		_pages = new int[pages];
		var end = nonPaged;
		for ( var i = 0; i < pages; i++ )
		{
			_pages[i] = end;
			end += _pageSizes[i];
		}

		if ( patchCount == 0 )
		{
			if ( end != decompressedSize )
				throw new InvalidDataException( $"{path}: page data does not fill the pak ({end} of {decompressedSize} bytes)." );
			_data = top;
		}
		else
		{
			// The patch runs over this pak's data and then the older paks', rebuilding every page, starting from the first one
			// this pak carries itself; those come straight after the edit stream and are copied as they are.
			_data = new byte[end + RTechDecompressor.Padding];
			top.AsSpan( 0, nonPaged ).CopyTo( _data );
			var source = LoadPatchSource( fileSystem, path, top, decompressedSize, patchLevels, headerSize, isV8 );
			var ownPages = nonPaged + patchStreamSize;
			var patcher = new RPakPatcher( top.AsSpan( nonPaged, patchStreamSize ).ToArray(), source, ownPages, decompressedSize - ownPages );
			for ( var i = 0; i < pages; i++ )
			{
				var page = (firstPage + i) % pages;
				if ( !patcher.Fill( _data.AsSpan( _pages[page], _pageSizes[page] ) ) )
					throw new InvalidDataException( $"{path}: patch stream ended before page {page} was rebuilt." );
			}
		}

		Assets = new Asset[assets];
		for ( var i = 0; i < assets; i++ )
		{
			var a = assetTable + i * assetSize;
			if ( isV8 )
			{
				Assets[i] = new Asset(
					BinaryPrimitives.ReadUInt64LittleEndian( span[a..] ),
					BinaryPrimitives.ReadUInt32LittleEndian( span[(a + 0x4C)..] ),
					top[a + 0x48],
					new PagePtr( I32( a + 0x10 ), I32( a + 0x14 ) ),
					new PagePtr( I32( a + 0x18 ), I32( a + 0x1C ) ),
					BinaryPrimitives.ReadInt64LittleEndian( span[(a + 0x20)..] ),
					I32( a + 0x44 ),
					BinaryPrimitives.ReadInt64LittleEndian( span[(a + 0x28)..] ) );
			}
			else
			{
				Assets[i] = new Asset(
					BinaryPrimitives.ReadUInt64LittleEndian( span[a..] ),
					BinaryPrimitives.ReadUInt32LittleEndian( span[(a + 0x44)..] ),
					I32( a + 0x40 ),
					new PagePtr( I32( a + 0x10 ), I32( a + 0x14 ) ),
					new PagePtr( I32( a + 0x18 ), I32( a + 0x1C ) ),
					BinaryPrimitives.ReadInt64LittleEndian( span[(a + 0x20)..] ),
					I32( a + 0x3C ) );
			}
		}
	}

	/// <summary>
	/// What a patch reads from: this pak's decompressed data, then the data of each pak its header lists, in that order and
	/// without their headers. Those are the same pak at earlier patch levels, "name.rpak" for 0 and "name(NN).rpak" after.
	/// </summary>
	private static byte[] LoadPatchSource( BaseFileSystem fileSystem, string path, byte[] top, long topSize, int[] patchLevels, int headerSize, bool isV8 )
	{
		var name = System.Text.RegularExpressions.Regex.Replace( System.IO.Path.GetFileNameWithoutExtension( path ), @"\(\d+\)$", "" );
		var directory = path[..(path.LastIndexOf( '/' ) + 1)];
		var older = patchLevels.Select( level => Load( fileSystem, $"{directory}{name}{(level == 0 ? "" : $"({level:D2})")}.rpak" ) ).ToArray();
		var dcmpOffset = isV8 ? 0x30 : 0x28;
		int DataSize( byte[] pak ) => (int)BinaryPrimitives.ReadInt64LittleEndian( pak.AsSpan( dcmpOffset ) ) - headerSize;

		var source = new byte[topSize + older.Sum( pak => (long)DataSize( pak ) )];
		top.AsSpan( 0, (int)topSize ).CopyTo( source );
		var at = (int)topSize;
		foreach ( var pak in older )
		{
			pak.AsSpan( headerSize, DataSize( pak ) ).CopyTo( source.AsSpan( at ) );
			at += DataSize( pak );
		}
		return source;
	}

	public int PageSize( int pageIndex ) => (uint)pageIndex < _pageSizes.Length ? _pageSizes[pageIndex] : 0;

	public ReadOnlySpan<byte> Read( PagePtr pointer, int length )
	{
		if ( !pointer.IsValid || pointer.Index >= _pages.Length )
			throw new InvalidDataException( $"{Path}: invalid page pointer {pointer}." );
		return _data.AsSpan( _pages[pointer.Index] + pointer.Offset, length );
	}

	public ReadOnlySpan<byte> ReadPageRemaining( PagePtr pointer )
	{
		if ( !pointer.IsValid || pointer.Index >= _pages.Length )
			throw new InvalidDataException( $"{Path}: invalid page pointer {pointer}." );
		return _data.AsSpan( _pages[pointer.Index] + pointer.Offset, _pageSizes[pointer.Index] - pointer.Offset );
	}

	public PagePtr ReadPointer( PagePtr pointer, int offset )
	{
		var span = Read( pointer with { Offset = pointer.Offset + offset }, 8 );
		return new PagePtr( BinaryPrimitives.ReadInt32LittleEndian( span ), BinaryPrimitives.ReadInt32LittleEndian( span[4..] ) );
	}

	public string ReadString( PagePtr pointer )
	{
		if ( !pointer.IsValid || pointer.Index >= _pages.Length )
			return null;
		var start = _pages[pointer.Index] + pointer.Offset;
		var end = Array.IndexOf( _data, (byte)0, start );
		if ( end < 0 )
			return null;
		return Encoding.UTF8.GetString( _data, start, end - start );
	}

	/// <summary>
	/// Respawn's asset GUID, as rtech_game.dll hashes a name: four bytes at a time, with '\' read as '/' and case folded by
	/// clearing bit 5 of every byte, each word mixed into the hash by multiplication; the last, partial word and the length
	/// finish it.
	/// </summary>
	public static ulong Guid( string text )
	{
		// Zero-terminated, with room to read the last word whole.
		var bytes = new byte[Encoding.UTF8.GetByteCount( text ) + 4];
		Encoding.UTF8.GetBytes( text, bytes );

		static uint ZeroBytes( uint word ) => (word - 0x01010101u) & ~word & 0x80808080u;
		static ulong Mix( uint word ) => ((ulong)(word & 0xDFDFDFDFu) * 0xFB8C4D96501UL) >> 24;

		ulong hash = 0;
		for ( var offset = 0; ; offset += 4 )
		{
			var word = BinaryPrimitives.ReadUInt32LittleEndian( bytes.AsSpan( offset ) );
			var end = ZeroBytes( word );
			word -= ((ZeroBytes( word ^ 0x5C5C5C5Cu ) >> 7) & 0x01010101u) * (uint)('\\' - '/');
			if ( end != 0 )
			{
				var length = (ulong)(offset + System.Numerics.BitOperations.TrailingZeroCount( end ) / 8);
				var head = (end & (0u - end)) - 1;
				return hash * 0x633D5F1UL + Mix( word & head ) - length * 0xAE502812AA7333UL;
			}
			hash = hash * 0x633D5F1UL + Mix( word );
			hash ^= hash >> 61;
		}
	}
}
