using System.Buffers.Binary;
using System.Numerics;

namespace Marathon.Tiger;

/// <summary>
/// AES-128 in GCM mode, decryption only and without tag verification: GCM decryption is
/// plain CTR keyed off the nonce, so that's all it takes to read package blocks. Pure managed
/// code (the S-box and round tables are computed at startup) so it runs inside the s&amp;box sandbox.
/// </summary>
public sealed class Aes128Gcm
{
	static readonly byte[] SBox = BuildSBox();

	readonly byte[] _roundKeys = new byte[176];
	readonly uint[] _rk = new uint[44];

	public Aes128Gcm( ReadOnlySpan<byte> key )
	{
		if ( key.Length != 16 ) throw new ArgumentException( "AES-128 needs a 16 byte key" );
		ExpandKey( key );
		for ( int i = 0; i < 44; i++ ) _rk[i] = BinaryPrimitives.ReadUInt32LittleEndian( _roundKeys.AsSpan( i * 4 ) );
	}

	/// <summary>Decrypts <paramref name="data"/> in place using a 12 byte GCM nonce.</summary>
	public void DecryptInPlace( ReadOnlySpan<byte> nonce, Span<byte> data )
	{
		if ( nonce.Length != 12 ) throw new ArgumentException( "GCM nonce must be 12 bytes" );

		uint n0 = BinaryPrimitives.ReadUInt32LittleEndian( nonce );
		uint n1 = BinaryPrimitives.ReadUInt32LittleEndian( nonce[4..] );
		uint n2 = BinaryPrimitives.ReadUInt32LittleEndian( nonce[8..] );
		Span<byte> stream = stackalloc byte[16];

		// J0 = nonce || 1; the payload starts at inc32(J0) = 2. The counter is big-endian.
		uint ctr = 2;
		int offset = 0;
		for ( ; offset + 16 <= data.Length; offset += 16, ctr++ )
		{
			EncryptBlock( n0, n1, n2, BinaryPrimitives.ReverseEndianness( ctr ), out uint k0, out uint k1, out uint k2, out uint k3 );
			var block = data.Slice( offset, 16 );
			BinaryPrimitives.WriteUInt32LittleEndian( block, BinaryPrimitives.ReadUInt32LittleEndian( block ) ^ k0 );
			BinaryPrimitives.WriteUInt32LittleEndian( block[4..], BinaryPrimitives.ReadUInt32LittleEndian( block[4..] ) ^ k1 );
			BinaryPrimitives.WriteUInt32LittleEndian( block[8..], BinaryPrimitives.ReadUInt32LittleEndian( block[8..] ) ^ k2 );
			BinaryPrimitives.WriteUInt32LittleEndian( block[12..], BinaryPrimitives.ReadUInt32LittleEndian( block[12..] ) ^ k3 );
		}

		if ( offset < data.Length )
		{
			EncryptBlock( n0, n1, n2, BinaryPrimitives.ReverseEndianness( ctr ), out uint k0, out uint k1, out uint k2, out uint k3 );
			BinaryPrimitives.WriteUInt32LittleEndian( stream, k0 );
			BinaryPrimitives.WriteUInt32LittleEndian( stream[4..], k1 );
			BinaryPrimitives.WriteUInt32LittleEndian( stream[8..], k2 );
			BinaryPrimitives.WriteUInt32LittleEndian( stream[12..], k3 );
			for ( int i = 0; offset + i < data.Length; i++ ) data[offset + i] ^= stream[i];
		}
	}

	/// <summary>
	/// One AES-128 block with 32-bit lookup tables. Each column is a little-endian uint
	/// (row r in bits 8r..8r+7); T0..T3 fold SubBytes and MixColumns together.
	/// </summary>
	void EncryptBlock( uint i0, uint i1, uint i2, uint i3, out uint o0, out uint o1, out uint o2, out uint o3 )
	{
		var rk = _rk;
		uint s0 = i0 ^ rk[0], s1 = i1 ^ rk[1], s2 = i2 ^ rk[2], s3 = i3 ^ rk[3];

		for ( int round = 1; round < 10; round++ )
		{
			int k = round * 4;
			uint t0 = T0[s0 & 0xFF] ^ T1[(s1 >> 8) & 0xFF] ^ T2[(s2 >> 16) & 0xFF] ^ T3[s3 >> 24] ^ rk[k];
			uint t1 = T0[s1 & 0xFF] ^ T1[(s2 >> 8) & 0xFF] ^ T2[(s3 >> 16) & 0xFF] ^ T3[s0 >> 24] ^ rk[k + 1];
			uint t2 = T0[s2 & 0xFF] ^ T1[(s3 >> 8) & 0xFF] ^ T2[(s0 >> 16) & 0xFF] ^ T3[s1 >> 24] ^ rk[k + 2];
			uint t3 = T0[s3 & 0xFF] ^ T1[(s0 >> 8) & 0xFF] ^ T2[(s1 >> 16) & 0xFF] ^ T3[s2 >> 24] ^ rk[k + 3];
			s0 = t0; s1 = t1; s2 = t2; s3 = t3;
		}

		o0 = Last( s0, s1, s2, s3 ) ^ rk[40];
		o1 = Last( s1, s2, s3, s0 ) ^ rk[41];
		o2 = Last( s2, s3, s0, s1 ) ^ rk[42];
		o3 = Last( s3, s0, s1, s2 ) ^ rk[43];
	}

	/// <summary>Final round column: SubBytes + ShiftRows, no MixColumns.</summary>
	static uint Last( uint a, uint b, uint c, uint d ) =>
		SBox[a & 0xFF] | (uint)SBox[(b >> 8) & 0xFF] << 8 | (uint)SBox[(c >> 16) & 0xFF] << 16 | (uint)SBox[d >> 24] << 24;

	static readonly uint[] T0 = new uint[256], T1 = new uint[256], T2 = new uint[256], T3 = new uint[256];

	static Aes128Gcm()
	{
		for ( int x = 0; x < 256; x++ )
		{
			uint s = SBox[x];
			uint s2 = XTime( (byte)s );
			uint s3 = s2 ^ s;
			uint t = s2 | s << 8 | s << 16 | s3 << 24;
			T0[x] = t;
			T1[x] = BitOperations.RotateLeft( t, 8 );
			T2[x] = BitOperations.RotateLeft( t, 16 );
			T3[x] = BitOperations.RotateLeft( t, 24 );
		}
	}

	static byte XTime( byte b ) => (byte)((b << 1) ^ ((b & 0x80) != 0 ? 0x1B : 0));

	void ExpandKey( ReadOnlySpan<byte> key )
	{
		key.CopyTo( _roundKeys );
		byte rcon = 1;

		for ( int i = 16; i < 176; i += 4 )
		{
			byte t0 = _roundKeys[i - 4], t1 = _roundKeys[i - 3], t2 = _roundKeys[i - 2], t3 = _roundKeys[i - 1];

			if ( i % 16 == 0 )
			{
				byte tmp = t0;
				t0 = (byte)(SBox[t1] ^ rcon);
				t1 = SBox[t2];
				t2 = SBox[t3];
				t3 = SBox[tmp];
				rcon = XTime( rcon );
			}

			_roundKeys[i] = (byte)(_roundKeys[i - 16] ^ t0);
			_roundKeys[i + 1] = (byte)(_roundKeys[i - 15] ^ t1);
			_roundKeys[i + 2] = (byte)(_roundKeys[i - 14] ^ t2);
			_roundKeys[i + 3] = (byte)(_roundKeys[i - 13] ^ t3);
		}
	}

	static byte[] BuildSBox()
	{
		var sbox = new byte[256];
		for ( int i = 0; i < 256; i++ )
		{
			byte b = (byte)i;
			byte inv = 0;
			if ( b != 0 )
			{
				// Brute-force multiplicative inverse in GF(2^8); runs once for 256 values.
				for ( int x = 1; x < 256; x++ )
				{
					if ( GfMul( b, (byte)x ) == 1 ) { inv = (byte)x; break; }
				}
			}

			int s = inv;
			int r = inv;
			for ( int k = 0; k < 4; k++ )
			{
				r = ((r << 1) | (r >> 7)) & 0xFF;
				s ^= r;
			}
			sbox[i] = (byte)(s ^ 0x63);
		}
		return sbox;
	}

	static byte GfMul( byte a, byte b )
	{
		byte p = 0;
		while ( b != 0 )
		{
			if ( (b & 1) != 0 ) p ^= a;
			a = XTime( a );
			b >>= 1;
		}
		return p;
	}
}
