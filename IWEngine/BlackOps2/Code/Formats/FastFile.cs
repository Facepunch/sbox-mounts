using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace BlackOps2.Formats;

/// <summary>
/// Opens a Black Ops II PC fastfile (.ff) and returns the unpacked zone image.
/// The body is a run of small records shared round-robin between four streams. Each record is
/// enciphered with Salsa20 (its nonce depends on the records before it in the same stream) and
/// is then its own raw deflate block.
/// </summary>
public static class FastFile
{
	const int Streams = 4;
	const int MaxRecord = 0x8000;
	const int ReadWindow = 0x80000;
	const int HashSlots = 200;
	const int HashSize = 20;
	const int Version = 147;

	// Format constant used by every retail PC zone; published by the open source modding tools.
	static readonly uint[] Key = [0x2F8A1D64, 0xA63A1DE3, 0xC9BB2236, 0x228785CE, 0xF8B0429D, 0x41929BED, 0xB688BF30, 0xBE50DC5E];

	/// <summary>Unpack a whole fastfile. The passed bytes are used as scratch space.</summary>
	public static byte[] Unpack( string path, byte[] file )
	{
		if ( file.Length < 312 || Encoding.ASCII.GetString( file, 0, 8 ) != "TAff0100" )
			throw new InvalidDataException( $"{Path.GetFileName( path )} is not a retail Black Ops II fastfile" );
		if ( BitConverter.ToInt32( file, 8 ) != Version )
			throw new InvalidDataException( $"{Path.GetFileName( path )} has an unsupported version" );

		int nameLength = Array.IndexOf( file, (byte)0, 24, 32 ) - 24;
		if ( nameLength <= 0 ) throw new InvalidDataException( "Fastfile has no zone name" );

		// Find the records
		var records = new System.Collections.Generic.List<(int Offset, int Length)>();
		int at = 312;
		while ( true )
		{
			int left = ReadWindow - at % ReadWindow;
			if ( left < 4 ) at += left;
			if ( at + 4 > file.Length ) break;
			int length = BitConverter.ToInt32( file, at );
			if ( length == 0 ) break;
			if ( length < 0 || length > MaxRecord || at + 4 + length > file.Length )
				throw new InvalidDataException( $"Bad fastfile record at {at:x}" );
			records.Add( (at + 4, length) );
			at += 4 + length;
		}

		// The streams don't depend on each other, so each gets a thread
		var output = new byte[records.Count][];
		Sandbox.Utility.Parallel.For( 0, Streams, stream =>
		{
			var table = new byte[HashSlots * HashSize];
			for ( int slot = 0; slot < HashSlots; slot++ )
				for ( int b = 0; b < HashSize; b++ )
				{
					int word = ((slot * Streams + stream) * HashSize + b) / 4;
					table[slot * HashSize + b] = file[24 + word % nameLength];
				}

			int current = 0;
			Span<byte> hash = stackalloc byte[HashSize];
			var plain = new byte[MaxRecord];
			for ( int i = stream; i < records.Count; i += Streams )
			{
				var (offset, length) = records[i];
				var data = file.AsSpan( offset, length );
				Salsa20( BitConverter.ToUInt32( table, current * HashSize ), BitConverter.ToUInt32( table, current * HashSize + 4 ), data );

				SHA1.HashData( data, hash );
				current = (current + 1) % HashSlots;
				for ( int b = 0; b < HashSize; b++ ) table[current * HashSize + b] ^= hash[b];

				using var inflate = new DeflateStream( new MemoryStream( file, offset, length ), CompressionMode.Decompress );
				int size = inflate.ReadAtLeast( plain, plain.Length, false );
				output[i] = plain.AsSpan( 0, size ).ToArray();
			}
		} );

		long total = 0;
		foreach ( var part in output ) total += part.Length;
		var image = new byte[total];
		int position = 0;
		foreach ( var part in output )
		{
			part.CopyTo( image, position );
			position += part.Length;
		}
		return image;
	}

	static void Salsa20( uint nonce0, uint nonce1, Span<byte> data )
	{
		Span<uint> s = [0x61707865, Key[0], Key[1], Key[2], Key[3], 0x3320646e, nonce0, nonce1, 0, 0, 0x79622d32, Key[4], Key[5], Key[6], Key[7], 0x6b206574];
		Span<uint> x = stackalloc uint[16];
		for ( int at = 0; at < data.Length; at += 64, s[8]++ )
		{
			s.CopyTo( x );
			for ( int round = 0; round < 10; round++ )
			{
				Mix( x, 0, 4, 8, 12 ); Mix( x, 5, 9, 13, 1 ); Mix( x, 10, 14, 2, 6 ); Mix( x, 15, 3, 7, 11 );
				Mix( x, 0, 1, 2, 3 ); Mix( x, 5, 6, 7, 4 ); Mix( x, 10, 11, 8, 9 ); Mix( x, 15, 12, 13, 14 );
			}
			int count = Math.Min( 64, data.Length - at );
			for ( int i = 0; i < count; i++ )
				data[at + i] ^= (byte)((x[i >> 2] + s[i >> 2]) >> ((i & 3) * 8));
		}
	}

	static void Mix( Span<uint> x, int a, int b, int c, int d )
	{
		x[b] ^= uint.RotateLeft( x[a] + x[d], 7 );
		x[c] ^= uint.RotateLeft( x[b] + x[a], 9 );
		x[d] ^= uint.RotateLeft( x[c] + x[b], 13 );
		x[a] ^= uint.RotateLeft( x[d] + x[c], 18 );
	}
}
