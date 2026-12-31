using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace UnrealEngine4.Formats;

public sealed class PakEntry
{
	public required string Path { get; init; }
	public long Offset { get; init; }
	public long CompressedSize { get; init; }
	public long UncompressedSize { get; init; }
	public byte CompressionMethod { get; init; }
	public byte Flags { get; init; }
	public uint CompressionBlockSize { get; init; }
	public (long Start, long End)[] Blocks { get; init; } = [];
	public int HeaderSize { get; init; }
	public bool IsCompressed => CompressionMethod != 0;
	public bool IsEncrypted => ( Flags & 1 ) != 0;
	public bool IsDeleted => ( Flags & 2 ) != 0;
}

public sealed class PakArchive : IDisposable
{
	const uint Magic = 0x5A6F12E1;
	const int FooterSize = 172;
	const int CompressionSlots = 4;

	readonly Stream _stream;
	readonly object _gate = new();
	readonly Dictionary<string, PakEntry> _entries = new( StringComparer.OrdinalIgnoreCase );

	public string MountPoint { get; }
	public IReadOnlyDictionary<string, PakEntry> Entries => _entries;
	public int Count => _entries.Count;
	public string Name { get; }

	public PakArchive( Stream stream, string name )
	{
		_stream = stream ?? throw new ArgumentNullException( nameof( stream ) );
		Name = name;
		if ( !stream.CanSeek ) throw new InvalidDataException( $"Pak stream {name} is not seekable" );
		var length = stream.Length;
		if ( length < FooterSize ) throw new InvalidDataException( $"Pak {name} is too short" );

		stream.Position = length - FooterSize;
		var footer = ReadExactly( FooterSize );
		var magic = BinaryPrimitives.ReadUInt32LittleEndian( footer );
		var version = BinaryPrimitives.ReadInt32LittleEndian( footer.AsSpan( 4 ) );
		var indexOffset = BinaryPrimitives.ReadInt64LittleEndian( footer.AsSpan( 8 ) );
		var indexSize = BinaryPrimitives.ReadInt64LittleEndian( footer.AsSpan( 16 ) );
		if ( magic != Magic || version != 8 )
			throw new InvalidDataException( $"Unsupported pak footer magic=0x{magic:X8} version={version} in {name}" );

		var methods = new List<string> { "None" };
		for ( var i = 0; i < CompressionSlots; i++ )
		{
			var slot = Encoding.ASCII.GetString( footer, 44 + i * 32, 32 ).TrimEnd( '\0' );
			if ( slot.Length > 0 ) methods.Add( slot );
		}

		if ( indexOffset < 0 || indexSize <= 0 || indexOffset + indexSize > length )
			throw new InvalidDataException( $"Invalid pak index range in {name}" );

		stream.Position = indexOffset;
		var index = ReadExactly( checked( (int)indexSize ) );
		var cursor = 0;
		MountPoint = ReadFString( index, ref cursor );
		var count = ReadInt( index, ref cursor );
		if ( count < 0 ) throw new InvalidDataException( $"Invalid pak entry count {count} in {name}" );

		for ( var i = 0; i < count; i++ )
		{
			var path = NormalizePath( ReadFString( index, ref cursor ) );
			var offset = ReadInt64( index, ref cursor );
			var compressedSize = ReadInt64( index, ref cursor );
			var uncompressedSize = ReadInt64( index, ref cursor );
			var method = index[cursor++];
			cursor += 20; // hash

			(long Start, long End)[] blocks = [];
			if ( method != 0 )
			{
				var blockCount = ReadInt( index, ref cursor );
				if ( blockCount < 0 || blockCount > 100_000_000 )
					throw new InvalidDataException( $"Invalid pak block count {blockCount} for {path}" );
				blocks = new (long, long)[blockCount];
				for ( var b = 0; b < blockCount; b++ )
				{
					var start = ReadInt64( index, ref cursor );
					var end = ReadInt64( index, ref cursor );
					if ( start < 0 || end < start )
						throw new InvalidDataException( $"Invalid pak block range for {path}" );
					blocks[b] = (start, end);
				}
			}

			var flags = index[cursor++];
			var blockSize = ReadUInt32( index, ref cursor );
			if ( ( flags & 1 ) != 0 ) throw new InvalidDataException( $"Encrypted pak entries are unsupported ({path})" );
			if ( method != 0 && ( method >= methods.Count || !methods[method].Equals( "Zlib", StringComparison.OrdinalIgnoreCase ) ) )
				throw new InvalidDataException( $"Unsupported pak compression method {method} ({ ( method < methods.Count ? methods[method] : "?" ) }) for {path}" );

			var headerSize = 24 + 1 + 20 + ( method != 0 ? 4 + blocks.Length * 16 : 0 ) + 1 + 4;
			var entry = new PakEntry
			{
				Path = path,
				Offset = offset,
				CompressedSize = compressedSize,
				UncompressedSize = uncompressedSize,
				CompressionMethod = method,
				Flags = flags,
				CompressionBlockSize = blockSize,
				Blocks = blocks,
				HeaderSize = headerSize
			};
			if ( entry.IsDeleted && entry.UncompressedSize == 0 ) continue;
			_entries[path] = entry;
		}
	}

	public PakEntry? Find( string path ) =>
		_entries.TryGetValue( NormalizePath( path ), out var entry ) ? entry : null;

	public byte[] Read( PakEntry entry ) => ReadRange( entry, 0, checked( (int)entry.UncompressedSize ) );

	public byte[] ReadRange( PakEntry entry, long offset, int length )
	{
		if ( offset < 0 || length < 0 || offset + length > entry.UncompressedSize )
			throw new InvalidDataException( $"Pak range out of bounds for {entry.Path}" );
		if ( length == 0 ) return [];

		if ( !entry.IsCompressed )
		{
			if ( entry.UncompressedSize != entry.CompressedSize )
				throw new InvalidDataException( $"Uncompressed pak entry size mismatch for {entry.Path}" );
			lock ( _gate )
			{
				_stream.Position = entry.Offset + entry.HeaderSize + offset;
				return ReadExactlyUnlocked( length );
			}
		}

		if ( entry.CompressionBlockSize == 0 || entry.Blocks.Length == 0 )
			throw new InvalidDataException( $"Compressed pak entry has no blocks ({entry.Path})" );

		var result = new byte[length];
		var resultPos = 0;
		var firstBlock = (int)( offset / entry.CompressionBlockSize );
		var lastBlock = (int)( ( offset + length - 1 ) / entry.CompressionBlockSize );
		if ( firstBlock < 0 || lastBlock >= entry.Blocks.Length )
			throw new InvalidDataException( $"Pak block index out of bounds for {entry.Path}" );

		for ( var blockIndex = firstBlock; blockIndex <= lastBlock; blockIndex++ )
		{
			var block = entry.Blocks[blockIndex];
			var compressedLength = checked( (int)( block.End - block.Start ) );
			if ( compressedLength <= 2 )
				throw new InvalidDataException( $"Truncated compressed pak block in {entry.Path}" );

			byte[] compressed;
			lock ( _gate )
			{
				_stream.Position = entry.Offset + block.Start;
				compressed = ReadExactlyUnlocked( compressedLength );
			}

			var blockStart = (long)blockIndex * entry.CompressionBlockSize;
			var blockUncompressedLength = (int)Math.Min( entry.CompressionBlockSize, entry.UncompressedSize - blockStart );
			var decompressed = DecompressZlibBlock( compressed, blockUncompressedLength, entry.Path );

			var copyStart = Math.Max( offset, blockStart );
			var copyEnd = Math.Min( offset + length, blockStart + blockUncompressedLength );
			var count = checked( (int)( copyEnd - copyStart ) );
			Buffer.BlockCopy( decompressed, (int)( copyStart - blockStart ), result, resultPos, count );
			resultPos += count;
		}

		if ( resultPos != length ) throw new InvalidDataException( $"Short pak read in {entry.Path}" );
		return result;
	}

	static byte[] DecompressZlibBlock( byte[] compressed, int expectedLength, string path )
	{
		// UE4 paks use standard zlib streams. Skip the 2-byte zlib header; DeflateStream reads raw deflate.
		using var input = new MemoryStream( compressed, 2, compressed.Length - 2, writable: false );
		using var deflate = new DeflateStream( input, CompressionMode.Decompress );
		var output = new byte[expectedLength];
		var total = 0;
		while ( total < expectedLength )
		{
			var read = deflate.Read( output, total, expectedLength - total );
			if ( read <= 0 ) break;
			total += read;
		}
		if ( total != expectedLength )
			throw new InvalidDataException( $"Pak block decompressed to {total} bytes, expected {expectedLength} in {path}" );
		return output;
	}

	byte[] ReadExactly( int length )
	{
		lock ( _gate ) return ReadExactlyUnlocked( length );
	}

	byte[] ReadExactlyUnlocked( int length )
	{
		var buffer = new byte[length];
		var total = 0;
		while ( total < length )
		{
			var read = _stream.Read( buffer, total, length - total );
			if ( read <= 0 ) throw new EndOfStreamException( $"Unexpected end of pak {Name}" );
			total += read;
		}
		return buffer;
	}

	public static string NormalizePath( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return string.Empty;
		path = path.Replace( '\\', '/' );
		while ( path.StartsWith( "../", StringComparison.Ordinal ) ) path = path[3..];
		path = path.TrimStart( '/' );
		return path;
	}

	static string ReadFString( byte[] data, ref int cursor )
	{
		var length = ReadInt( data, ref cursor );
		if ( length == 0 ) return string.Empty;
		if ( length == int.MinValue ) throw new InvalidDataException( "Corrupt FString length" );
		if ( length < 0 )
		{
			var bytes = checked( -length * 2 );
			if ( cursor + bytes > data.Length ) throw new InvalidDataException( "FString out of bounds" );
			var text = Encoding.Unicode.GetString( data, cursor, bytes );
			cursor += bytes;
			return text.TrimEnd( '\0' );
		}
		else
		{
			if ( cursor + length > data.Length ) throw new InvalidDataException( "FString out of bounds" );
			var text = Encoding.Latin1.GetString( data, cursor, length );
			cursor += length;
			return text.TrimEnd( '\0' );
		}
	}

	static int ReadInt( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of pak index" );
		var value = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}

	static long ReadInt64( byte[] data, ref int cursor )
	{
		if ( cursor + 8 > data.Length ) throw new InvalidDataException( "Unexpected end of pak index" );
		var value = BinaryPrimitives.ReadInt64LittleEndian( data.AsSpan( cursor ) );
		cursor += 8;
		return value;
	}

	static uint ReadUInt32( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of pak index" );
		var value = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}

	public void Dispose() => _stream.Dispose();
}
