using System.Buffers;
using System.Text;

namespace UnrealEngine5;

/// <summary>UE Pak v11. Keep the compact index and resolve records only when a loader requests them.</summary>
internal sealed class PakFile( Stream stream ) : IDisposable
{
	readonly byte[] block = new byte[65538];
	byte[] index;
	int entries;
	int oodle;

	public PakDirectory ReadDirectory( string project )
	{
		// FPakInfo ends with the index SHA-1 and five 32-byte compression method names.
		using var footer = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		const int footerSize = 1 + 4 + 4 + 8 + 8 + 20 + 5 * 32;
		if ( stream.Length < footerSize ) throw new InvalidDataException( "Truncated Pak footer." );
		stream.Position = stream.Length - footerSize;
		if ( footer.ReadBoolean() ) throw new NotSupportedException( "Encrypted Pak index." );
		if ( footer.ReadUInt32() != 0x5A6F12E1 || footer.ReadInt32() != 11 )
			throw new InvalidDataException( "Expected an Unreal v11 Pak." );

		long offset = footer.ReadInt64();
		int size = checked((int)footer.ReadInt64());
		stream.Position += 20;
		for ( int i = 1; i <= 5; i++ )
		{
			if ( Encoding.ASCII.GetString( footer.ReadBytes( 32 ) ).TrimEnd( '\0' ) == "Oodle" )
				oodle = i;
		}

		index = ReadRange( offset, size );
		var reader = new UnrealReader( index );
		reader.String(); // Mount point
		int count = reader.Int32();
		reader.Int64(); // Path hash seed
		if ( reader.Int32() != 0 ) reader.Take( 36 ); // Path hash index
		if ( reader.Int32() == 0 ) throw new InvalidDataException( "Pak has no full directory index." );

		var paths = new UnrealReader( ReadRange( reader.Int64(), checked((int)reader.Int64()) ) );
		reader.Take( 20 );
		int length = reader.Int32();
		entries = reader.Position;
		reader.Take( length );

		return new PakDirectory( paths, count, length, project );
	}

	// A bank can have a large media chunk between its two indexes. Read only
	// the compression blocks intersecting the requested range.
	public byte[] Read( int location, int start = 0, int limit = int.MaxValue ) =>
		Read( location, start, limit, null );

	public void ReadBulk( int location, PooledBuffer<byte> buffer ) =>
		Read( location, 0, int.MaxValue, buffer );

	byte[] Read( int location, int start, int limit, PooledBuffer<byte> bulk )
	{
		var record = new UnrealReader( index, checked(entries + location) );
		uint flags = (uint)record.Int32();
		int method = (int)(flags >> 23) & 63;
		int count = (int)(flags >> 6) & 0xffff;
		if ( (flags & (1 << 22)) != 0 ) throw new NotSupportedException( "Encrypted Pak entry." );
		int blockSize = (flags & 63) == 63 ? record.Int32() : (int)(flags & 63) << 11;
		long offset = (flags & (1u << 31)) != 0 ? (uint)record.Int32() : record.Int64();
		int size = (flags & (1 << 30)) != 0 ? record.Int32() : checked((int)record.Int64());

		if ( start < 0 || start > size || limit < 0 ) throw new InvalidDataException( "Invalid Pak range." );
		int length = Math.Min( limit, size - start );
		if ( length == 0 ) return [];

		// The index points at an FPakEntry header followed by the optional block table.
		offset = checked(offset + 53);
		lock ( stream )
		{
			if ( method == 0 ) return ReadRange( checked(offset + start), length, bulk );
			if ( method != oodle ) throw new NotSupportedException( $"Pak compression method {method}." );

			long packed = (flags & (1 << 29)) != 0 ? (uint)record.Int32() : record.Int64();
			offset = checked(offset + 4 + 16 * count);
			if ( count == 1 ) blockSize = size;
			if ( blockSize is <= 0 or > 65536 || size <= 0 || (size - 1) / blockSize + 1 != count ||
				packed <= 0 || offset < 0 || offset > stream.Length - packed )
				throw new InvalidDataException( "Invalid Pak compression blocks." );

			int end = start + length;
			int first = start / blockSize * blockSize;
			int last = (int)Math.Min( size, ((end - 1) / blockSize + 1L) * blockSize );
			int blocks = (last - first - 1) / blockSize + 1;
			var data = bulk?.Rent( last - first ) ?? new byte[last - first];
			for ( int i = 0; i < first / blockSize; i++ )
			{
				int bytes = record.Int32();
				CheckBlock( bytes, packed );
				offset += bytes;
				packed -= bytes;
			}

			stream.Position = offset;
			for ( int i = 0; i < blocks; i += BatchSize )
			{
				int n = Math.Min( blocks - i, BatchSize );
				for ( int j = 0; j < n; j++ )
				{
					int bytes = count == 1 ? checked((int)packed) : record.Int32();
					CheckBlock( bytes, packed );
					blockOffsets[j + 1] = blockOffsets[j] + bytes;
					packed -= bytes;
				}

				DecodeBatch( data, i * blockSize, last - first, blockSize, n );
			}
			if ( last == size && packed != 0 ) throw new InvalidDataException( "Incorrect compressed size." );
			return length == last - first ? data : data.AsSpan( start - first, length ).ToArray();
		}
	}

	// Pak compression blocks are independent. Coalesce consecutive reads and
	// give each worker its own decoder and disjoint output range. The stream
	// lock also protects the scratch buffers until the synchronous batch joins.
	const int BatchSize = 64;
	readonly int[] blockOffsets = new int[BatchSize + 1];
	readonly Kraken[] decoders = new Kraken[8];

	static void CheckBlock( int bytes, long remaining )
	{
		if ( bytes <= 0 || bytes > 65538 || bytes > remaining )
			throw new InvalidDataException( "Invalid Pak block size." );
	}

	void DecodeBatch( byte[] data, int start, int end, int blockSize, int count )
	{
		int size = blockOffsets[count];
		var input = size <= block.Length ? block : ArrayPool<byte>.Shared.Rent( size );
		try
		{
			stream.ReadExactly( input, 0, size );
			int workers = Math.Min( decoders.Length, count / 2 );
			if ( workers < 2 )
			{
				DecodeBlocks( 0, 1, input, data, start, end, blockSize, count );
				return;
			}
			DecodeParallel( workers, input, data, start, end, blockSize, count );
		}
		finally
		{
			if ( input != block ) ArrayPool<byte>.Shared.Return( input );
		}
	}

	void DecodeParallel( int workers, byte[] input, byte[] data, int start, int end, int blockSize, int count )
	{
		try
		{
			Sandbox.Utility.Parallel.For( 0, workers, i => DecodeBlocks( i, workers, input, data, start, end, blockSize, count ) );
		}
		catch ( AggregateException e )
		{
			throw new InvalidDataException( "Failed to decompress Pak blocks.", e );
		}
	}

	void DecodeBlocks( int worker, int stride, byte[] input, byte[] data, int start, int end, int blockSize, int count )
	{
		var decoder = decoders[worker] ??= new Kraken();
		for ( int i = worker; i < count; i += stride )
		{
			int pos = start + i * blockSize;
			decoder.Decode( input.AsSpan( blockOffsets[i], blockOffsets[i + 1] - blockOffsets[i] ),
				data.AsSpan( pos, Math.Min( blockSize, end - pos ) ) );
		}
	}

	byte[] ReadRange( long offset, int size, PooledBuffer<byte> bulk = null )
	{
		if ( offset < 0 || size < 0 || offset > stream.Length - size )
			throw new InvalidDataException( "Invalid Pak range." );
		stream.Position = offset;
		var data = bulk?.Rent( size ) ?? new byte[size];
		stream.ReadExactly( data, 0, size );
		return data;
	}

	public void Dispose()
	{
		lock ( stream )
			stream.Dispose();
	}
}
