using System;
using System.Text;

namespace GoldSrc.Nexon;

internal static class NexonArchive
{
	internal readonly record struct Entry( string Path, int Storage, uint Offset, int StoredSize, int Size, byte PathSeed );

	static readonly byte[] DirectoryMask = [0x19, 0x5b, 0x7b, 0x2c, 0x65, 0x5e, 0x79, 0x25, 0x6e, 0x4b, 0x07, 0x21, 0x62, 0x7f, 0x00, 0x29];
	const int Signature = 0x0052414e;

	internal static IEnumerable<Entry> ReadDirectory( Stream archive )
	{
		using var reader = new BinaryReader( archive, Encoding.UTF8, true );
		if ( archive.Length < 16 || reader.ReadInt32() != Signature || reader.ReadInt32() != 0x01000000 )
			throw new InvalidDataException( "Invalid Nexon archive header" );

		archive.Position = archive.Length - 8;
		int bytes = reader.ReadInt32() ^ 0x4076551f;
		if ( bytes <= 0 || bytes > archive.Length - 16 || reader.ReadInt32() != Signature )
			throw new InvalidDataException( "Invalid Nexon archive footer" );

		long directoryStart = archive.Length - 8 - bytes;
		archive.Position = directoryStart;
		var packed = reader.ReadBytes( bytes );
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
		archive.Position = entry.Offset;
		var data = new byte[entry.StoredSize];
		archive.ReadExactly( data );
		if ( entry.Storage == 0 ) return data;
		var mask = new byte[16];
		byte seed = entry.PathSeed;
		for ( int i = 0; i < mask.Length; i++ ) mask[i] = seed = unchecked((byte)(seed * 109 + 57));
		for ( int i = 0; i < data.Length; i++ ) data[i] ^= mask[i % 16];
		if ( entry.Storage == 1 ) return data;

		var result = new byte[entry.Size];
		int src = 0, dst = 0;
		while ( src < data.Length )
		{
			byte control = data[src++];
			int run = control >> 5;
			int lower = control & 31;
			if ( run == 0 )
			{
				int literals = lower + 1;
				data.AsSpan( src, literals ).CopyTo( result.AsSpan( dst, literals ) );
				src += literals;
				dst += literals;
				continue;
			}

			if ( run == 7 ) run += data[src++];
			run += 2;
			int back = (lower << 8) + data[src++] + 1;
			if ( back > dst || run > result.Length - dst ) throw new InvalidDataException( "Invalid Nexon back-reference" );
			for ( int end = dst + run; dst < end; dst++ ) result[dst] = result[dst - back];
		}
		if ( dst != result.Length ) throw new InvalidDataException( "Incomplete Nexon entry" );
		return result;
	}
}
