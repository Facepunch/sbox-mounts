using System;
using System.Buffers.Binary;

namespace Prey.Archives;

/// <summary>
/// The Twofish cipher with a 128-bit key, as a counter-mode stream: how CryEngine scrambles the files in its archives.
/// Safe to use from several threads at once.
/// </summary>
internal sealed class Twofish
{
	readonly uint[] keys = new uint[40];
	readonly uint[] s0 = new uint[256], s1 = new uint[256], s2 = new uint[256], s3 = new uint[256];

	static readonly byte[] Q0 = Permutation( 0x817D6F320B59ECA4, 0xECB81235F4A6709D, 0xBA5E6D90C8F32471, 0xD7F4126E9B3085CA );
	static readonly byte[] Q1 = Permutation( 0x28BDF76E31940AC5, 0x1E2B4C376DA5F908, 0x4C75169A0ED82B3F, 0xB951C3DE647F208A );
	static readonly uint[][] Mds = MakeMds();

	/// <summary>One of the cipher's two byte permutations, from its four tables of sixteen nibbles.</summary>
	static byte[] Permutation( ulong t0, ulong t1, ulong t2, ulong t3 )
	{
		static int At( ulong table, int i ) => (int)(table >> (60 - 4 * i)) & 15;
		var result = new byte[256];
		for ( int x = 0; x < 256; x++ )
		{
			int a = x >> 4, b = x & 15;
			(a, b) = (a ^ b, a ^ ((b >> 1) | ((b & 1) << 3)) ^ ((a * 8) & 15));
			(a, b) = (At( t0, a ), At( t1, b ));
			(a, b) = (a ^ b, a ^ ((b >> 1) | ((b & 1) << 3)) ^ ((a * 8) & 15));
			(a, b) = (At( t2, a ), At( t3, b ));
			result[x] = (byte)(b << 4 | a);
		}
		return result;
	}

	static int Multiply( int a, int b, int polynomial )
	{
		int result = 0;
		for ( ; b != 0; b >>= 1 )
		{
			if ( (b & 1) != 0 )
				result ^= a;
			a <<= 1;
			if ( (a & 256) != 0 )
				a ^= polynomial;
		}
		return result;
	}

	static uint[][] MakeMds()
	{
		// By column, then row
		int[][] matrix = { new[] { 0x01, 0x5B, 0xEF, 0xEF }, new[] { 0xEF, 0xEF, 0x5B, 0x01 }, new[] { 0x5B, 0xEF, 0x01, 0xEF }, new[] { 0x5B, 0x01, 0xEF, 0x5B } };
		var result = new uint[4][];
		for ( int c = 0; c < 4; c++ )
		{
			result[c] = new uint[256];
			for ( int y = 0; y < 256; y++ )
				for ( int r = 0; r < 4; r++ )
					result[c][y] |= (uint)Multiply( matrix[c][r], y, 0x169 ) << (8 * r);
		}
		return result;
	}

	/// <summary>The key-dependent box for one byte of a word.</summary>
	static uint Box( int column, int x, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second )
	{
		var (a, b, c) = column switch { 0 => (Q0, Q0, Q1), 1 => (Q1, Q0, Q0), 2 => (Q0, Q1, Q1), _ => (Q1, Q1, Q0) };
		return Mds[column][c[b[a[x] ^ first[column]] ^ second[column]]];
	}

	static uint RotateLeft( uint x, int n ) => x << n | x >> (32 - n);

	public Twofish( ReadOnlySpan<byte> key )
	{
		byte[] even = { key[0], key[1], key[2], key[3] }, even2 = { key[8], key[9], key[10], key[11] };
		byte[] odd = { key[4], key[5], key[6], key[7] }, odd2 = { key[12], key[13], key[14], key[15] };

		static uint H( int x, byte[] low, byte[] high ) => Box( 0, x, high, low ) ^ Box( 1, x, high, low ) ^ Box( 2, x, high, low ) ^ Box( 3, x, high, low );
		for ( int i = 0; i < 20; i++ )
		{
			uint a = H( 2 * i, even, even2 ), b = RotateLeft( H( 2 * i + 1, odd, odd2 ), 8 );
			keys[2 * i] = a + b;
			keys[2 * i + 1] = RotateLeft( a + 2 * b, 9 );
		}

		int[][] rs =
		{
			new[] { 0x01, 0xA4, 0x55, 0x87, 0x5A, 0x58, 0xDB, 0x9E }, new[] { 0xA4, 0x56, 0x82, 0xF3, 0x1E, 0xC6, 0x68, 0xE5 },
			new[] { 0x02, 0xA1, 0xFC, 0xC1, 0x47, 0xAE, 0x3D, 0x19 }, new[] { 0xA4, 0x55, 0x87, 0x5A, 0x58, 0xDB, 0x9E, 0x03 },
		};
		var sums = new byte[2][];
		for ( int half = 0; half < 2; half++ )
		{
			sums[half] = new byte[4];
			for ( int r = 0; r < 4; r++ )
				for ( int c = 0; c < 8; c++ )
					sums[half][r] ^= (byte)Multiply( rs[r][c], key[8 * half + c], 0x14D );
		}

		for ( int x = 0; x < 256; x++ )
		{
			s0[x] = Box( 0, x, sums[0], sums[1] );
			s1[x] = Box( 1, x, sums[0], sums[1] );
			s2[x] = Box( 2, x, sums[0], sums[1] );
			s3[x] = Box( 3, x, sums[0], sums[1] );
		}
	}

	uint G( uint x ) => s0[x & 255] ^ s1[x >> 8 & 255] ^ s2[x >> 16 & 255] ^ s3[x >> 24];

	void Encrypt( uint a, uint b, uint c, uint d, Span<byte> output )
	{
		a ^= keys[0];
		b ^= keys[1];
		c ^= keys[2];
		d ^= keys[3];
		for ( int i = 0; i < 16; i++ )
		{
			uint t0 = G( a ), t1 = G( RotateLeft( b, 8 ) );
			c ^= t0 + t1 + keys[8 + 2 * i];
			c = c >> 1 | c << 31;
			d = (d << 1 | d >> 31) ^ (t0 + 2 * t1 + keys[9 + 2 * i]);
			(a, b, c, d) = (c, d, a, b);
		}

		BinaryPrimitives.WriteUInt32LittleEndian( output, c ^ keys[4] );
		BinaryPrimitives.WriteUInt32LittleEndian( output.Slice( 4 ), d ^ keys[5] );
		BinaryPrimitives.WriteUInt32LittleEndian( output.Slice( 8 ), a ^ keys[6] );
		BinaryPrimitives.WriteUInt32LittleEndian( output.Slice( 12 ), b ^ keys[7] );
	}

	/// <summary>
	/// Scrambles or unscrambles in place, counting up from <paramref name="start"/> (16 bytes, lowest first). A part of
	/// something longer begins <paramref name="from"/> bytes into that.
	/// </summary>
	public void Apply( Span<byte> data, ReadOnlySpan<byte> start, long from = 0 )
	{
		ulong first = BinaryPrimitives.ReadUInt64LittleEndian( start ), high = BinaryPrimitives.ReadUInt64LittleEndian( start.Slice( 8 ) );
		ulong low = first + (ulong)(from / 16);
		if ( low < first )
			high++;
		int skip = (int)(from % 16);
		Span<byte> pad = stackalloc byte[16];
		for ( int at = 0; at < data.Length; )
		{
			Encrypt( (uint)low, (uint)(low >> 32), (uint)high, (uint)(high >> 32), pad );
			int count = Math.Min( 16 - skip, data.Length - at );
			for ( int i = 0; i < count; i++ )
				data[at + i] ^= pad[skip + i];
			at += count;
			skip = 0;
			if ( ++low == 0 )
				high++;
		}
	}
}
