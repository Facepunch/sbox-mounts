using System.IO;

namespace PerfectDark.Formats;

/// <summary>
/// Raw deflate (RFC 1951) decoder. Written here because the mount may only use what the s&box compiler
/// allows, and so the bytes consumed can be reported: the ROM does not record compressed lengths.
/// </summary>
public static class Inflate
{
	static readonly int[] LengthBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
	static readonly int[] LengthExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
	static readonly int[] DistBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
	static readonly int[] DistExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
	static readonly int[] CodeLengthOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

	/// <summary>A canonical Huffman code, decoded a bit at a time by code length.</summary>
	sealed class Code
	{
		readonly int[] _count = new int[16];
		readonly int[] _symbol;

		public Code( int[] lengths, int offset, int n )
		{
			_symbol = new int[n];
			for ( int i = 0; i < n; i++ ) _count[lengths[offset + i]]++;
			_count[0] = 0;

			var next = new int[16];
			for ( int len = 1; len < 16; len++ ) next[len] = next[len - 1] + _count[len - 1];
			for ( int i = 0; i < n; i++ )
			{
				int len = lengths[offset + i];
				if ( len != 0 ) _symbol[next[len]++] = i;
			}
		}

		public int Decode( ref State s )
		{
			int code = 0, first = 0, index = 0;
			for ( int len = 1; len < 16; len++ )
			{
				code |= s.Bit();
				int count = _count[len];
				if ( code - count < first ) return _symbol[index + (code - first)];
				index += count;
				first = (first + count) << 1;
				code <<= 1;
			}

			throw new InvalidDataException( "Bad Huffman code in compressed data" );
		}
	}

	struct State
	{
		public byte[] Src;
		public int Pos;
		public int End;
		public int BitBuf;
		public int BitCount;

		public int Bit()
		{
			if ( BitCount == 0 )
			{
				if ( Pos >= End ) throw new InvalidDataException( "Compressed data ended early" );
				BitBuf = Src[Pos++];
				BitCount = 8;
			}

			int bit = BitBuf & 1;
			BitBuf >>= 1;
			BitCount--;
			return bit;
		}

		public int Bits( int n )
		{
			int value = 0;
			for ( int i = 0; i < n; i++ ) value |= Bit() << i;
			return value;
		}
	}

	static Code _fixedLit, _fixedDist;

	static void EnsureFixed()
	{
		if ( _fixedLit is not null ) return;
		var lengths = new int[288 + 30];
		for ( int i = 0; i < 288; i++ ) lengths[i] = i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8;
		for ( int i = 0; i < 30; i++ ) lengths[288 + i] = 5;
		_fixedDist = new Code( lengths, 288, 30 );
		_fixedLit = new Code( lengths, 0, 288 );
	}

	/// <summary>
	/// Inflate a raw deflate stream that is known to produce <paramref name="expectedLength"/> bytes.
	/// </summary>
	/// <param name="consumed">How many source bytes the stream occupied.</param>
	public static byte[] Raw( byte[] src, int offset, int expectedLength, out int consumed )
	{
		var s = new State { Src = src, Pos = offset, End = src.Length };
		var dst = new byte[expectedLength];
		int o = 0;
		bool last;

		do
		{
			last = s.Bit() == 1;
			int type = s.Bits( 2 );

			if ( type == 0 )
			{
				s.BitCount = 0;
				if ( s.Pos + 4 > s.End ) throw new InvalidDataException( "Compressed data ended early" );
				int len = src[s.Pos] | src[s.Pos + 1] << 8;
				int nlen = src[s.Pos + 2] | src[s.Pos + 3] << 8;
				s.Pos += 4;
				if ( (len ^ 0xFFFF) != nlen ) throw new InvalidDataException( "Bad stored block in compressed data" );
				if ( s.Pos + len > s.End ) throw new InvalidDataException( "Compressed data ended early" );
				if ( o + len > dst.Length ) throw new InvalidDataException( "Compressed data is longer than its header says" );
				System.Array.Copy( src, s.Pos, dst, o, len );
				s.Pos += len;
				o += len;
				continue;
			}

			Code lit, dist;
			if ( type == 1 )
			{
				EnsureFixed();
				lit = _fixedLit;
				dist = _fixedDist;
			}
			else if ( type == 2 )
			{
				ReadDynamic( ref s, out lit, out dist );
			}
			else
			{
				throw new InvalidDataException( "Bad block type in compressed data" );
			}

			while ( true )
			{
				int sym = lit.Decode( ref s );
				if ( sym == 256 ) break;

				if ( sym < 256 )
				{
					if ( o >= dst.Length ) throw new InvalidDataException( "Compressed data is longer than its header says" );
					dst[o++] = (byte)sym;
					continue;
				}

				sym -= 257;
				if ( sym >= 29 ) throw new InvalidDataException( "Bad length code in compressed data" );
				int len = LengthBase[sym] + s.Bits( LengthExtra[sym] );

				int dsym = dist.Decode( ref s );
				if ( dsym >= 30 ) throw new InvalidDataException( "Bad distance code in compressed data" );
				int distance = DistBase[dsym] + s.Bits( DistExtra[dsym] );

				if ( distance > o ) throw new InvalidDataException( "Compressed data refers before its start" );
				if ( o + len > dst.Length ) throw new InvalidDataException( "Compressed data is longer than its header says" );
				for ( int i = 0; i < len; i++, o++ ) dst[o] = dst[o - distance];
			}
		}
		while ( !last );

		if ( o != dst.Length ) throw new InvalidDataException( "Compressed data is shorter than its header says" );

		consumed = s.Pos - offset;
		return dst;
	}

	static void ReadDynamic( ref State s, out Code lit, out Code dist )
	{
		int nlit = s.Bits( 5 ) + 257;
		int ndist = s.Bits( 5 ) + 1;
		int ncode = s.Bits( 4 ) + 4;
		if ( nlit > 286 || ndist > 30 ) throw new InvalidDataException( "Bad code counts in compressed data" );

		var lengths = new int[320];
		for ( int i = 0; i < ncode; i++ ) lengths[CodeLengthOrder[i]] = s.Bits( 3 );
		var lengthCode = new Code( lengths, 0, 19 );

		System.Array.Clear( lengths, 0, lengths.Length );
		int index = 0;
		while ( index < nlit + ndist )
		{
			int sym = lengthCode.Decode( ref s );
			if ( sym < 16 )
			{
				lengths[index++] = sym;
				continue;
			}

			int value = 0, repeat;
			if ( sym == 16 )
			{
				if ( index == 0 ) throw new InvalidDataException( "Bad code lengths in compressed data" );
				value = lengths[index - 1];
				repeat = 3 + s.Bits( 2 );
			}
			else if ( sym == 17 ) repeat = 3 + s.Bits( 3 );
			else repeat = 11 + s.Bits( 7 );

			if ( index + repeat > nlit + ndist ) throw new InvalidDataException( "Bad code lengths in compressed data" );
			while ( repeat-- > 0 ) lengths[index++] = value;
		}

		lit = new Code( lengths, 0, nlit );
		dist = new Code( lengths, nlit, ndist );
	}
}
