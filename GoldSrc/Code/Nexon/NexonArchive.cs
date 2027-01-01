using System;
using System.Text;
using System.Buffers;

namespace GoldSrc.Nexon;

internal static class NexonArchive
{
	internal readonly record struct Entry( string Path, int Storage, uint Offset, int StoredSize, int Size, byte PathSeed );

	static readonly byte[] DirectoryMask = [0x19, 0x5b, 0x7b, 0x2c, 0x65, 0x5e, 0x79, 0x25, 0x6e, 0x4b, 0x07, 0x21, 0x62, 0x7f, 0x00, 0x29];
	const int Signature = 0x0052414e;

	internal static byte[] ReadDirectoryBytes( Stream archive, out long directoryStart )
	{
		using var reader = new BinaryReader( archive, Encoding.UTF8, true );
		if ( archive.Length < 16 || reader.ReadInt32() != Signature || reader.ReadInt32() != 0x01000000 )
			throw new InvalidDataException( "Invalid Nexon archive header" );

		archive.Position = archive.Length - 8;
		int bytes = reader.ReadInt32() ^ 0x4076551f;
		if ( bytes <= 0 || bytes > archive.Length - 16 || reader.ReadInt32() != Signature )
			throw new InvalidDataException( "Invalid Nexon archive footer" );

		directoryStart = archive.Length - 8 - bytes;
		archive.Position = directoryStart;
		return reader.ReadBytes( bytes );
	}

	internal static IEnumerable<Entry> ReadDirectory( byte[] packed, long directoryStart )
	{
		for ( int i = 0; i < packed.Length; i++ ) packed[i] ^= DirectoryMask[i % 16];
		using var directory = new BinaryReader( new MemoryStream( BZip2Decoder.Decompress( packed ) ) );
		if ( directory.ReadInt32() is not (1 or 2) ) throw new InvalidDataException( "Unknown Nexon directory version" );
		directory.ReadBytes( 12 );
		int count = directory.ReadInt32();
		if ( count < 0 ) throw new InvalidDataException( "Invalid Nexon entry count" );
		for ( int i = 0; i < count; i++ )
		{
			var name = directory.ReadBytes( directory.ReadUInt16() );
			int storage = directory.ReadInt32();
			uint offset = directory.ReadUInt32();
			int stored = directory.ReadInt32(), size = directory.ReadInt32();
			directory.ReadInt64(); // Timestamp and checksum.
			if ( storage is < 0 or > 2 || stored < 0 || size < 0 || offset + (long)stored > directoryStart
				|| (storage != 2 && stored != size) ) throw new InvalidDataException( "Invalid Nexon entry" );

			// Only the low byte of the filename hash contributes to the rotating payload mask.
			byte seed = 0;
			foreach ( byte b in name ) seed = unchecked((byte)((seed * 1000003) ^ b));
			yield return new( Encoding.UTF8.GetString( name ).TrimStart( '/' ), storage, offset, stored, size, unchecked((byte)(seed ^ name.Length)) );
		}
	}

	internal static byte[] Read( Stream archive, Entry entry )
	{
		var result = new byte[entry.Size];
		ReadInto( archive, entry, result );
		return result;
	}

	// A short destination requests a prefix, e.g. a Studio header. A literal uses
	// at most two input bytes per output byte, including its control byte.
	internal static void ReadInto( Stream archive, Entry entry, Span<byte> result, Span<byte> scratch = default )
	{
		archive.Position = entry.Offset;
		if ( entry.Storage != 2 )
		{
			archive.ReadExactly( result );
			if ( entry.Storage == 1 ) Unmask( result, entry.PathSeed );
			return;
		}

		int stored = (int)Math.Min( entry.StoredSize, result.Length * 2L + 32 );
		byte[] rented = null;
		if ( scratch.Length < stored ) scratch = rented = ArrayPool<byte>.Shared.Rent( stored );
		try
		{
			var packed = scratch[..stored];
			archive.ReadExactly( packed );
			Unmask( packed, entry.PathSeed );
			Unpack( packed, result, result.Length < entry.Size );
		}
		finally
		{
			if ( rented is not null ) ArrayPool<byte>.Shared.Return( rented );
		}
	}

	static void Unmask( Span<byte> data, byte seed )
	{
		Span<byte> mask = stackalloc byte[16];
		for ( int i = 0; i < mask.Length; i++ ) mask[i] = seed = unchecked((byte)(seed * 109 + 57));
		for ( int i = 0; i < data.Length; i++ ) data[i] ^= mask[i % 16];
	}

	static void Unpack( ReadOnlySpan<byte> data, Span<byte> result, bool prefix )
	{
		int src = 0, dst = 0;
		while ( src < data.Length && (!prefix || dst < result.Length) )
		{
			byte control = data[src++];
			int run = control >> 5;
			int lower = control & 31;
			if ( run == 0 )
			{
				int literals = lower + 1;
				if ( prefix ) literals = Math.Min( literals, result.Length - dst );
				data.Slice( src, literals ).CopyTo( result[dst..] );
				src += literals;
				dst += literals;
				continue;
			}

			if ( run == 7 ) run += data[src++];
			run += 2;
			int back = (lower << 8) + data[src++] + 1;
			if ( prefix ) run = Math.Min( run, result.Length - dst );
			if ( back > dst || run > result.Length - dst ) throw new InvalidDataException( "Invalid Nexon back-reference" );
			if ( run <= back )
			{
				result.Slice( dst - back, run ).CopyTo( result[dst..] );
				dst += run;
			}
			else
			{
				for ( int end = dst + run; dst < end; dst++ ) result[dst] = result[dst - back];
			}
		}
		if ( dst != result.Length ) throw new InvalidDataException( "Incomplete Nexon entry" );
	}
}
