namespace Marathon.Tiger;

/// <summary>Where package files come from: the s&amp;box mount filesystem, or plain disk in tools.</summary>
public interface IPackageSource
{
	Stream OpenRead( string fileName );
}

/// <summary>Decompresses one Oodle-compressed block. Returns the number of bytes written.</summary>
public interface IBlockDecompressor
{
	int Decompress( ReadOnlySpan<byte> input, Span<byte> output );
}

/// <summary>
/// Recently decoded blocks of every open package: consecutive entries usually share a block.
/// Decoding happens outside the lock, so workers can decode different blocks at once.
/// A block's array is used again once it has left the cache and nobody reads it any more: a map decodes tens of thousands
/// of them, and arrays this large are only cleaned up by the garbage collector's rare full collections.
/// </summary>
public sealed class BlockCache
{
	/// <summary>Blocks kept while something large is being read, and otherwise: each is a quarter of a megabyte.</summary>
	public const int Busy = 384, Idle = 96;

	int _capacity = Busy;

	/// <summary>A decoded block. Its array may be longer than the data. Only to be read between taking and releasing it.</summary>
	public sealed class Block
	{
		public readonly byte[] Data = new byte[TigerPackage.BlockSize];
		public int Length;
		internal int Readers;
		internal bool Kept;
	}

	/// <summary>Blocks that are in nobody's use, kept for later.</summary>
	int Spare => _capacity / 6;

	readonly Dictionary<(ushort Package, int Block), Block> _blocks = new();
	readonly Queue<(ushort, int)> _order = new();
	readonly Stack<Block> _free = new();

	/// <summary>Null if it has to be decoded: into an <see cref="Empty"/> one, then <see cref="Add"/>.</summary>
	public Block Take( (ushort, int) key )
	{
		lock ( _blocks )
		{
			if ( !_blocks.TryGetValue( key, out var block ) ) return null;
			block.Readers++;
			return block;
		}
	}

	/// <summary>A block to fill, held by whoever asks.</summary>
	public Block Empty()
	{
		lock ( _blocks )
			if ( _free.TryPop( out var free ) )
			{
				free.Readers = 1;
				return free;
			}
		return new Block { Readers = 1 };
	}

	/// <summary>Keeps a filled block for others. Whoever filled it still has to release it.</summary>
	public void Add( (ushort, int) key, Block block )
	{
		lock ( _blocks )
		{
			if ( !_blocks.TryAdd( key, block ) ) return;
			block.Kept = true;
			_order.Enqueue( key );
			Shrink();
		}
	}

	void Shrink()
	{
		while ( _order.Count > _capacity )
			if ( _blocks.Remove( _order.Dequeue(), out var old ) )
			{
				old.Kept = false;
				Reuse( old );
			}
	}

	/// <summary>Keeps this many blocks from now on.</summary>
	public void Keep( int most )
	{
		lock ( _blocks )
		{
			_capacity = most;
			Shrink();
			while ( _free.Count > Spare ) _free.Pop();
		}
	}

	public void Release( Block block )
	{
		lock ( _blocks )
		{
			block.Readers--;
			Reuse( block );
		}
	}

	void Reuse( Block block )
	{
		if ( block.Readers == 0 && !block.Kept && _free.Count < Spare ) _free.Push( block );
	}

	public void Clear()
	{
		lock ( _blocks )
		{
			foreach ( var block in _blocks.Values ) block.Kept = false;
			_blocks.Clear();
			_order.Clear();
			_free.Clear();
		}
	}
}

public readonly record struct PackageEntry( uint Reference, int Type, int SubType, int StartingBlock, int StartingBlockOffset, int FileSize );

public readonly record struct PackageBlock( uint Offset, uint Size, ushort PatchId, ushort Flags, byte[] GcmTag )
{
	public bool Compressed => (Flags & 0x1) != 0;
	public bool Encrypted => (Flags & 0x2) != 0;
	public bool AltCipher => (Flags & 0x4) != 0;
	public bool Redacted => (Flags & 0x8) != 0;
}

/// <summary>
/// One Tiger engine package (version 53: Destiny 2 Beyond Light and later, and Marathon).
/// A package is a set of patch files "{base}_{patch}.pkg"; the highest patch holds the
/// current header, and each block names the patch file its bytes live in.
/// </summary>
public sealed class TigerPackage
{
	public const int BlockSize = 0x40000;
	public const ushort SupportedVersion = 53;

	static readonly byte[] Key0 = { 0xD6, 0x2A, 0xB2, 0xC1, 0x0C, 0xC0, 0x1B, 0xC5, 0x35, 0xDB, 0x7B, 0x86, 0x55, 0xC7, 0xDC, 0x3B };
	static readonly byte[] Key1 = { 0x3A, 0x4A, 0x5D, 0x36, 0x73, 0xA6, 0x60, 0x58, 0x7E, 0x63, 0xE6, 0x76, 0xE4, 0x08, 0x92, 0xB5 };
	static readonly byte[] NonceBase = { 0x84, 0xDF, 0x11, 0xC0, 0xAC, 0xAB, 0xFA, 0x20, 0x33, 0x11, 0x26, 0x99 };

	static readonly Aes128Gcm Cipher0 = new( Key0 );
	static readonly Aes128Gcm Cipher1 = new( Key1 );

	readonly IPackageSource _source;
	readonly IBlockDecompressor _oodle;
	readonly byte[] _nonce;
	readonly BlockCache _blocks;

	public string BaseName { get; }
	public ushort PackageId { get; }
	public ushort PatchId { get; }
	public ulong GroupId { get; }
	public PackageEntry[] Entries { get; }
	public PackageBlock[] Blocks { get; }

	/// <summary>(64-bit hash, tag hash) pairs this package publishes.</summary>
	public (ulong Hash, uint Tag)[] Hash64 { get; }

	TigerPackage( IPackageSource source, IBlockDecompressor oodle, BlockCache blocks, string baseName, byte[] header, Stream stream )
	{
		_source = source;
		_oodle = oodle;
		_blocks = blocks ?? new();
		BaseName = baseName;

		var version = BitConverter.ToUInt16( header, 0x00 );
		if ( version != SupportedVersion )
			throw new InvalidDataException( $"{baseName}: unsupported package version {version}" );

		GroupId = BitConverter.ToUInt64( header, 0x08 );
		PackageId = BitConverter.ToUInt16( header, 0x10 );
		PatchId = BitConverter.ToUInt16( header, 0x30 );

		var entryCount = BitConverter.ToInt32( header, 0x60 );
		var entryOffset = BitConverter.ToUInt32( header, 0x64 );
		var blockCount = BitConverter.ToInt32( header, 0x68 );
		var blockOffset = BitConverter.ToUInt32( header, 0x6C );

		var entryBytes = ReadAt( stream, entryOffset, entryCount * 16 );
		Entries = new PackageEntry[entryCount];
		for ( int i = 0; i < entryCount; i++ )
		{
			int o = i * 16;
			var reference = BitConverter.ToUInt32( entryBytes, o );
			var typeInfo = BitConverter.ToUInt32( entryBytes, o + 4 );
			var blockInfo = BitConverter.ToUInt64( entryBytes, o + 8 );
			Entries[i] = new PackageEntry(
				reference,
				(int)((typeInfo >> 9) & 0x7F),
				(int)((typeInfo >> 6) & 0x7),
				(int)(blockInfo & 0x3FFF),
				(int)(((blockInfo >> 14) & 0x3FFF) << 4),
				(int)(blockInfo >> 28) );
		}

		var blockBytes = ReadAt( stream, blockOffset, blockCount * 48 );
		Blocks = new PackageBlock[blockCount];
		for ( int i = 0; i < blockCount; i++ )
		{
			int o = i * 48;
			Blocks[i] = new PackageBlock(
				BitConverter.ToUInt32( blockBytes, o ),
				BitConverter.ToUInt32( blockBytes, o + 4 ),
				BitConverter.ToUInt16( blockBytes, o + 8 ),
				BitConverter.ToUInt16( blockBytes, o + 10 ),
				blockBytes.AsSpan( o + 32, 16 ).ToArray() );
		}

		// 64-bit hash -> tag hash table: other packages reference some tags (mostly textures) this way.
		var hash64Count = BitConverter.ToInt32( header, 0xB8 );
		var hash64Offset = BitConverter.ToUInt32( header, 0xBC );
		if ( hash64Count > 0 && hash64Count < 1_000_000 )
		{
			var table = ReadAt( stream, hash64Offset, hash64Count * 16 );
			Hash64 = new (ulong, uint)[hash64Count];
			for ( int i = 0; i < hash64Count; i++ )
				Hash64[i] = (BitConverter.ToUInt64( table, i * 16 ), BitConverter.ToUInt32( table, i * 16 + 8 ));
		}
		else Hash64 = Array.Empty<(ulong, uint)>();

		_nonce = new byte[NonceBase.Length];
		Array.Copy( NonceBase, _nonce, NonceBase.Length );
		_nonce[0] ^= (byte)(PackageId >> 8);
		_nonce[1] = 0xEA;
		_nonce[11] ^= (byte)PackageId;
	}

	/// <summary>
	/// Opens a package from the file name of its newest patch, e.g. "w64_sr_gear_0157_3.pkg".
	/// </summary>
	public static TigerPackage Open( IPackageSource source, IBlockDecompressor oodle, string newestPatchFile, BlockCache blocks = null )
	{
		var name = Path.GetFileNameWithoutExtension( newestPatchFile );
		var baseName = name[..name.LastIndexOf( '_' )];

		using var stream = source.OpenRead( newestPatchFile );
		var header = ReadAt( stream, 0, 0x130 );
		return new TigerPackage( source, oodle, blocks, baseName, header, stream );
	}

	/// <summary>
	/// Groups package files by base name and returns the newest patch file of each.
	/// </summary>
	public static IEnumerable<string> NewestPatches( IEnumerable<string> fileNames )
	{
		var newest = new Dictionary<string, (int Patch, string File)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in fileNames )
		{
			if ( !file.EndsWith( ".pkg", StringComparison.OrdinalIgnoreCase ) ) continue;
			var name = Path.GetFileNameWithoutExtension( file );
			var us = name.LastIndexOf( '_' );
			if ( us < 0 || !int.TryParse( name[(us + 1)..], out var patch ) ) continue;
			var baseName = name[..us];
			if ( !newest.TryGetValue( baseName, out var cur ) || patch > cur.Patch )
				newest[baseName] = (patch, file);
		}
		foreach ( var v in newest.Values ) yield return v.File;
	}

	/// <summary>The global id other tags use to point at entry <paramref name="index"/> of this package.</summary>
	public uint TagHash( int index ) => 0x80800000u + ((uint)PackageId << 13) + (uint)index;

	public static (ushort PackageId, int Index) SplitTagHash( uint hash )
	{
		var v = hash - 0x80800000u;
		return ((ushort)(v >> 13), (int)(v & 0x1FFF));
	}

	/// <summary>Reads, decrypts and decompresses a whole entry.</summary>
	public byte[] ReadEntry( int index )
	{
		var entry = Entries[index];
		var result = new byte[entry.FileSize];
		ReadEntry( index, 0, result );
		return result;
	}

	/// <summary>Reads part of an entry, touching only the blocks that hold it.</summary>
	public void ReadEntry( int index, int offset, Span<byte> result )
	{
		var entry = Entries[index];
		if ( offset < 0 || offset + result.Length > entry.FileSize ) throw new InvalidDataException( $"{BaseName}: entry {index} read out of range" );
		int written = 0;
		int position = entry.StartingBlockOffset + offset;
		int block = entry.StartingBlock + position / BlockSize;
		int blockOffset = position % BlockSize;

		while ( written < result.Length )
		{
			var data = TakeBlock( block );
			int n = Math.Min( data.Length - blockOffset, result.Length - written );
			if ( n > 0 ) data.Data.AsSpan( blockOffset, n ).CopyTo( result[written..] );
			_blocks.Release( data );
			if ( n <= 0 ) throw new InvalidDataException( $"{BaseName}: entry {index} runs past block {block}" );
			written += n;
			blockOffset = 0;
			block++;
		}
	}

	/// <summary>A decoded block, to be released to the cache after reading.</summary>
	BlockCache.Block TakeBlock( int index )
	{
		var key = (PackageId, index);
		if ( _blocks.Take( key ) is { } cached ) return cached;
		var block = _blocks.Empty();
		try { Decode( index, block ); }
		catch
		{
			_blocks.Release( block );
			throw;
		}
		_blocks.Add( key, block );
		return block;
	}

	/// <summary>Reads, decrypts and decompresses a block.</summary>
	void Decode( int index, BlockCache.Block block )
	{
		var b = Blocks[index];
		int size = (int)b.Size;
		var rented = System.Buffers.ArrayPool<byte>.Shared.Rent( size );
		try
		{
			var data = rented.AsSpan( 0, size );
			using ( var stream = _source.OpenRead( $"{BaseName}_{b.PatchId}.pkg" ) )
			{
				stream.Seek( b.Offset, SeekOrigin.Begin );
				stream.ReadExactly( data );
			}
			if ( b.Encrypted )
			{
				if ( b.Redacted ) throw new InvalidDataException( $"{BaseName}: block {index} is redacted (no key)" );
				(b.AltCipher ? Cipher1 : Cipher0).DecryptInPlace( _nonce, data );
			}
			if ( !b.Compressed )
			{
				if ( size > block.Data.Length ) throw new InvalidDataException( $"{BaseName}: block {index} is too long" );
				data.CopyTo( block.Data );
				block.Length = size;
				return;
			}
			block.Length = _oodle.Decompress( data, block.Data );
			if ( block.Length <= 0 ) throw new InvalidDataException( $"{BaseName}: block {index} failed to decompress" );
		}
		finally { System.Buffers.ArrayPool<byte>.Shared.Return( rented ); }
	}

	static byte[] ReadAt( Stream stream, long offset, int length )
	{
		var buffer = new byte[length];
		stream.Seek( offset, SeekOrigin.Begin );
		int read = 0;
		while ( read < length )
		{
			int n = stream.Read( buffer, read, length - read );
			if ( n <= 0 ) throw new EndOfStreamException();
			read += n;
		}
		return buffer;
	}
}
