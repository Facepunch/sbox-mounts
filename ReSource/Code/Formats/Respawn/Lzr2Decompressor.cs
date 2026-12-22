using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;

namespace Respawn;

/// <summary>
/// Pure-managed decoder for Respawn's LZR2 compression (adaptive 2-state interleaved rANS + LZ77),
/// used by streamed Apex Legends UI image atlases (<c>uiia</c> compression mode 2, e.g. 0x2E / 0xEE).
/// </summary>
internal static class Lzr2Decompressor
{
	private static readonly byte[] PosIdxMaskForEnum = [0, 3, 7, 15];

	private struct BitReader
	{
		public uint Pending;
		public int BitsReady;
	}

	private struct RansReader
	{
		public ulong S0;
		public ulong S1;
		public byte[] Buf;
		public int Pos;
	}

	private sealed class OffsetDict
	{
		public readonly ushort[] Base = new ushort[9];           // 8 sym, scaleBits=12, rate=5
		public readonly ushort[][] Mru = new ushort[5][];        // 4 sym, scaleBits=14, rate=6
		public readonly ushort[] SmallUpper = new ushort[9];     // 8 sym, scaleBits=15, rate=7
		public readonly ushort[] SmallLower = new ushort[9];     // 8 sym, scaleBits=15, rate=5
		public readonly ushort[] LargeLower = new ushort[9];     // 8 sym, scaleBits=15, rate=6
		public readonly ushort[][] LargeMsb = new ushort[6][];   // 7 sym, scaleBits=13, rate=6

		public OffsetDict()
		{
			InitUniform( Base, 8, 12 );
			for ( int i = 0; i < 5; i++ )
			{
				Mru[i] = new ushort[5];
				InitUniform( Mru[i], 4, 14 );
			}
			InitUniform( SmallUpper, 8, 15 );
			InitUniform( SmallLower, 8, 15 );
			InitUniform( LargeLower, 8, 15 );
			for ( int i = 0; i < 6; i++ )
			{
				LargeMsb[i] = new ushort[8];
				InitUniform( LargeMsb[i], 7, 13 );
			}
		}
	}

	private sealed class Dict
	{
		public readonly ushort[] LitLenBase = new ushort[18];      // 17 sym, scaleBits=15, rate=6
		public readonly ushort[] LitLenLongUpper = new ushort[10]; // 9 sym,  scaleBits=14, rate=6
		public readonly ushort[] LitLenLongLower = new ushort[9];  // 8 sym,  scaleBits=15, rate=5

		public readonly ushort[] MatLenBase = new ushort[18];      // 17 sym, scaleBits=15, rate=6
		public readonly ushort[] MatLenMed = new ushort[18];       // 17 sym, scaleBits=14, rate=5
		public readonly ushort[] MatLenLongUpper = new ushort[18]; // 17 sym, scaleBits=15, rate=6
		public readonly ushort[] MatLenLongLower = new ushort[17]; // 16 sym, scaleBits=14, rate=6

		public readonly OffsetDict[] Offset = new OffsetDict[4];
		public ushort RawLiteralsCdf = 0x0800;
		public byte PosIdxMask;
		public byte MruCtx = 4;
		public byte ReferenceLiteral;
		public readonly uint[] Mru = [0x60, 0x80, 0x50, 0x70];

		public ushort[][] LitUpper;
		public ushort[][] LitLower;

		public Dict()
		{
			InitUniform( LitLenBase, 17, 15 );
			InitUniform( LitLenLongUpper, 9, 14 );
			InitUniform( LitLenLongLower, 8, 15 );
			InitUniform( MatLenBase, 17, 15 );
			InitUniform( MatLenMed, 17, 14 );
			InitUniform( MatLenLongUpper, 17, 15 );
			InitUniform( MatLenLongLower, 16, 14 );
			for ( int i = 0; i < 4; i++ )
				Offset[i] = new OffsetDict();
		}
	}

	private static void InitUniform( ushort[] cdf, int nSym, int scaleBits )
	{
		int total = 1 << scaleBits;
		cdf[0] = 0;
		for ( int i = 1; i < nSym; i++ )
			cdf[i] = (ushort)((i * total + (nSym >> 1)) / nSym);
		cdf[nSym] = (ushort)total;
	}

	/// <summary>Decompresses a complete LZR2 stream from <paramref name="src"/> and returns the exact decoded buffer.</summary>
	public static byte[] Decompress( byte[] src, int srcLen, int maxOutputSize = 8 * 1024 * 1024 )
	{
		if ( src is null || srcLen < 8 )
			throw new InvalidDataException( "LZR2: input buffer too short." );

		var padded = new byte[srcLen + 32];
		src.AsSpan( 0, srcLen ).CopyTo( padded );

		var br = new BitReader();
		int srcPos = 0;

		ulong ReadBits( int numBits )
		{
			if ( numBits == 0 ) return 0;
			int ready = br.BitsReady;
			if ( ready < numBits )
			{
				uint w0 = ReadU32( padded, srcPos );
				srcPos += 4;
				ulong acc = br.Pending | ((ulong)w0 << ready);
				int total = ready + 32;
				if ( total < numBits )
				{
					uint w1 = ReadU32( padded, srcPos );
					srcPos += 4;
					acc |= (ulong)w1 << total;
					int rem = numBits - total;
					br.Pending = w1 >> rem;
					br.BitsReady = 32 - rem;
				}
				else
				{
					br.Pending = (uint)(acc >> numBits);
					br.BitsReady = total - numBits;
				}
				return acc & ((1UL << numBits) - 1UL);
			}
			else
			{
				uint val = br.Pending;
				br.BitsReady = ready - numBits;
				br.Pending = val >> numBits;
				return val & ((1u << numBits) - 1u);
			}
		}

		// 1. Decode stream header
		int msb = (int)ReadBits( 6 );
		if ( msb > 57 )
			throw new InvalidDataException( $"LZR2: invalid decoded size exponent {msb}." );
		ulong decodedSizeU64 = (ReadBits( msb ) | (1UL << msb)) - 1UL;
		if ( decodedSizeU64 == 0 || decodedSizeU64 > (ulong)maxOutputSize )
			throw new InvalidDataException( $"LZR2: decoded size {decodedSizeU64} out of range." );
		int decodedSize = (int)decodedSizeU64;

		ulong maxComp = decodedSizeU64 + 100UL + (decodedSizeU64 >> 6);
		int compBits = 64 - BitOperations.LeadingZeroCount( maxComp );
		ulong compressedSize = ReadBits( compBits );
		if ( compressedSize == 0 )
			throw new InvalidDataException( "LZR2: zero compressed size." );

		int decWinExp = (int)ReadBits( 4 );
		int histWinExp = (int)ReadBits( 4 );
		int decodeWindowSize = 1 << (decWinExp + 9);
		int numBitsInPairCount = decWinExp + 8;
		_ = histWinExp;

		int posCtxBits = (int)ReadBits( 2 );
		int maxLitCodeLen = (int)ReadBits( 3 ) | 8;

		var dict = new Dict();
		dict.PosIdxMask = PosIdxMaskForEnum[posCtxBits & 3];
		int posCount = dict.PosIdxMask + 1;
		dict.LitUpper = new ushort[16 * posCount][];
		dict.LitLower = new ushort[256 * posCount][];
		for ( int i = 0; i < dict.LitUpper.Length; i++ )
			dict.LitUpper[i] = new ushort[17];
		for ( int i = 0; i < dict.LitLower.Length; i++ )
			dict.LitLower[i] = new ushort[17];

		if ( maxLitCodeLen <= 8 )
		{
			for ( int i = 0; i < dict.LitUpper.Length; i++ )
				InitUniform( dict.LitUpper[i], 16, 15 );
			for ( int i = 0; i < dict.LitLower.Length; i++ )
				InitUniform( dict.LitLower[i], 16, 15 );
		}
		else
		{
			int ready = br.BitsReady;
			int skip32 = (-ready) & 0x1F;
			int basePos = srcPos - (ready != 0 ? 4 : 0);
			var initLitLens = new byte[256];
			int bitsUsed = DecompressCodeLens( 256, padded, basePos + (skip32 >> 3), (-ready) & 7, maxLitCodeLen, initLitLens );
			InitDictForLiterals( dict, initLitLens );

			int nextPos = basePos + 4 * ((bitsUsed + skip32 + 31) >> 5);
			srcPos = nextPos;
			int remBits = (bitsUsed + skip32) & 0x1F;
			if ( remBits != 0 )
			{
				br.BitsReady = 32 - remBits;
				br.Pending = ReadU32( padded, nextPos - 4 ) >> remBits;
			}
			else
			{
				br.BitsReady = 0;
				br.Pending = 0;
			}
		}

		// 2. Decode body window-by-window
		var dst = new byte[decodedSize + 16];
		if ( decodedSize < 64 )
		{
			padded.AsSpan( srcPos, decodedSize ).CopyTo( dst );
			return dst.AsSpan( 0, decodedSize ).ToArray();
		}

		var rans = new RansReader { Buf = padded };
		int dstPos = 0;
		int windowEnd = Math.Min( decodeWindowSize, decodedSize );

		while ( true )
		{
			if ( windowEnd - dstPos <= 8 )
			{
				while ( dstPos < windowEnd )
					dst[dstPos++] = padded[srcPos++];
				break;
			}

			int numPairs = (int)ReadBits( numBitsInPairCount );
			int s0Bits = (int)ReadBits( 5 ) | 0x20;
			ulong s0 = ReadBits( s0Bits ) | (1UL << s0Bits);
			int s1Bits = (int)ReadBits( 5 ) | 0x20;
			ulong s1 = ReadBits( s1Bits ) | (1UL << s1Bits);

			rans.S0 = s0;
			rans.S1 = s1;
			rans.Pos = srcPos;

			while ( numPairs > 0 )
			{
				numPairs--;
				while ( true )
				{
					int litLen = RansRead( ref rans, dict.LitLenBase, 17, 15, 6 );
					if ( litLen != 0 )
					{
						if ( litLen == 16 )
						{
							int lo = RansRead( ref rans, dict.LitLenLongLower, 8, 15, 5 );
							int hi = RansRead( ref rans, dict.LitLenLongUpper, 9, 14, 6 );
							int baseLen;
							if ( hi > 5 )
							{
								int extra = RansReadRawBits( ref rans, hi - 3 );
								baseLen = (8 * extra) | (1 << hi);
							}
							else
							{
								baseLen = 8 * hi + 16;
							}
							litLen = lo + baseLen;
						}

						DecodeLiteralRun( ref rans, dict, dst, ref dstPos, litLen );
						if ( litLen == 511 )
							continue;
					}

					int matLen = RansRead( ref rans, dict.MatLenBase, 17, 15, 6 ) + 3;
					if ( matLen >= 18 )
					{
						if ( matLen == 18 )
						{
							matLen = RansRead( ref rans, dict.MatLenMed, 17, 14, 5 ) + 18;
						}
						else
						{
							RansReadPair( ref rans, dict.MatLenLongUpper, 17, 15, 6, dict.MatLenLongLower, 16, 14, 6, out int uSym, out int lSym );
							int extra = RansReadRawBits( ref rans, uSym + 1 );
							matLen = lSym | (32 << uSym) | (16 * extra);
						}
					}

					int offCtx = (matLen - 3) < 3 ? (matLen - 3) : 3;
					var od = dict.Offset[offCtx];
					int offBase = RansRead( ref rans, od.Base, 8, 12, 5 );
					uint matchDist;
					if ( offBase == 0 )
					{
						int mruIdx = RansRead( ref rans, od.Mru[dict.MruCtx], 4, 14, 6 );
						matchDist = dict.Mru[mruIdx];
						for ( int m = mruIdx; m > 0; m-- )
							dict.Mru[m] = dict.Mru[m - 1];
						dict.Mru[0] = matchDist;
						dict.MruCtx = 0;
					}
					else if ( offBase == 1 )
					{
						RansReadPair( ref rans, od.SmallUpper, 8, 15, 7, od.SmallLower, 8, 15, 5, out int su, out int sl );
						matchDist = (uint)((sl | (8 * su)) + 1);
					}
					else
					{
						int shift = 3 * offBase;
						RansReadPair( ref rans, od.LargeMsb[offBase - 2], 7, 13, 6, od.LargeLower, 8, 15, 6, out int lm, out int ll );
						int extra = RansReadRawBits( ref rans, shift - 3 );
						matchDist = (uint)((ll | (8 * extra) | ((lm + 1) << shift)) + 1);
						dict.Mru[3] = dict.Mru[2];
						dict.Mru[2] = dict.Mru[1];
						dict.Mru[1] = dict.Mru[0];
						dict.Mru[0] = matchDist;
						dict.MruCtx = (byte)(dict.MruCtx - (dict.MruCtx >> 2) + 1);
					}

					int srcOff = dstPos - (int)matchDist;
					if ( srcOff < 0 || dstPos + matLen > decodedSize )
						throw new InvalidDataException( $"LZR2: match out of bounds (dst={dstPos}, dist={matchDist}, len={matLen})." );
					for ( int k = 0; k < matLen; k++ )
						dst[dstPos + k] = dst[srcOff + k];
					dstPos += matLen;
					dict.ReferenceLiteral = dst[dstPos - 1];
					break;
				}
			}

			int tailLits = windowEnd - dstPos - 8;
			if ( tailLits > 0 )
				DecodeLiteralRun( ref rans, dict, dst, ref dstPos, tailLits );

			BinaryPrimitives.WriteUInt32LittleEndian( dst.AsSpan( dstPos ), (uint)rans.S1 );
			BinaryPrimitives.WriteUInt32LittleEndian( dst.AsSpan( dstPos + 4 ), (uint)rans.S0 );
			dstPos = windowEnd;
			srcPos = rans.Pos;
			if ( windowEnd == decodedSize )
				break;
			windowEnd = Math.Min( decodedSize, windowEnd + decodeWindowSize );
		}

		return dst.AsSpan( 0, decodedSize ).ToArray();
	}

	private static uint ReadU32( byte[] buf, int offset )
	{
		if ( (uint)offset + 4u > (uint)buf.Length )
			return 0;
		return BinaryPrimitives.ReadUInt32LittleEndian( buf.AsSpan( offset ) );
	}

	private static ulong ReadU64( byte[] buf, int offset )
	{
		if ( (uint)offset + 8u > (uint)buf.Length )
			return 0;
		return BinaryPrimitives.ReadUInt64LittleEndian( buf.AsSpan( offset ) );
	}

	private static int RansReadRawBits( ref RansReader r, int bits )
	{
		int val = (int)(r.S0 & ((1UL << bits) - 1UL));
		ulong next = r.S0 >> bits;
		if ( next < 0x100000000UL )
		{
			next = (next << 32) | ReadU32( r.Buf, r.Pos );
			r.Pos += 4;
		}
		r.S0 = r.S1;
		r.S1 = next;
		return val;
	}

	private static int RansRead( ref RansReader r, ushort[] cdf, int nSym, int scaleBits, int rate )
	{
		ulong mask = (1UL << scaleBits) - 1UL;
		uint v = (uint)(r.S0 & mask);
		int sym = 0;
		while ( sym + 1 < nSym && cdf[sym + 1] <= v )
			sym++;

		uint c0 = cdf[sym];
		uint c1 = cdf[sym + 1];
		ulong next = (r.S0 >> scaleBits) * (c1 - c0) + (v - c0);
		if ( next < 0x100000000UL )
		{
			next = (next << 32) | ReadU32( r.Buf, r.Pos );
			r.Pos += 4;
		}
		r.S0 = r.S1;
		r.S1 = next;

		UpdateCdf( cdf, nSym, scaleBits, rate, sym );
		return sym;
	}

	private static void RansReadPair( ref RansReader r,
		ushort[] cdfA, int nSymA, int scaleBitsA, int rateA,
		ushort[] cdfB, int nSymB, int scaleBitsB, int rateB,
		out int symA, out int symB )
	{
		uint vA = (uint)(r.S0 & ((1UL << scaleBitsA) - 1UL));
		uint vB = (uint)(r.S1 & ((1UL << scaleBitsB) - 1UL));

		int a = 0;
		while ( a + 1 < nSymA && cdfA[a + 1] <= vA ) a++;
		int b = 0;
		while ( b + 1 < nSymB && cdfB[b + 1] <= vB ) b++;

		uint a0 = cdfA[a], a1 = cdfA[a + 1];
		uint b0 = cdfB[b], b1 = cdfB[b + 1];
		ulong nextA = (r.S0 >> scaleBitsA) * (a1 - a0) + (vA - a0);
		ulong nextB = (r.S1 >> scaleBitsB) * (b1 - b0) + (vB - b0);
		if ( nextA < 0x100000000UL )
		{
			nextA = (nextA << 32) | ReadU32( r.Buf, r.Pos );
			r.Pos += 4;
		}
		if ( nextB < 0x100000000UL )
		{
			nextB = (nextB << 32) | ReadU32( r.Buf, r.Pos );
			r.Pos += 4;
		}
		r.S0 = nextA;
		r.S1 = nextB;

		UpdateCdf( cdfA, nSymA, scaleBitsA, rateA, a );
		UpdateCdf( cdfB, nSymB, scaleBitsB, rateB, b );
		symA = a;
		symB = b;
	}

	private static void UpdateCdf( ushort[] cdf, int nSym, int scaleBits, int rate, int sym )
	{
		int step = (1 << rate) - 1;
		int u = (1 << scaleBits) - (nSym - 1) * step;
		for ( int i = 1; i < nSym; i++ )
		{
			int target = (i > sym ? u : 0) + i * step;
			cdf[i] = (ushort)(cdf[i] + ((target - cdf[i]) >> rate));
		}
	}

	private static void DecodeLiteralRun( ref RansReader r, Dict dict, byte[] dst, ref int dstPos, int litLen )
	{
		int startPos = dstPos;
		int refLit = dict.ReferenceLiteral;
		dstPos += litLen;

		if ( litLen > 15 )
		{
			int cdf = dict.RawLiteralsCdf;
			int inv = 4096 - cdf;
			if ( (r.S0 & 0xFFFUL) < (ulong)cdf )
			{
				dict.RawLiteralsCdf = (ushort)(cdf + (inv >> 4));
				ulong next = (r.S0 & 0xFFFUL) + (ulong)cdf * (r.S0 >> 12);
				if ( next < 0x100000000UL )
				{
					next = (next << 32) | ReadU32( r.Buf, r.Pos );
					r.Pos += 4;
				}
				r.S0 = r.S1;
				r.S1 = next;
			}
			else
			{
				dict.RawLiteralsCdf = (ushort)(cdf - (cdf >> 4));
				ulong next = (r.S0 & 0xFFFUL) + (ulong)inv * (r.S0 >> 12) - (ulong)cdf;
				if ( next < 0x100000000UL )
				{
					next = (next << 32) | ReadU32( r.Buf, r.Pos );
					r.Pos += 4;
				}
				r.S0 = r.S1;
				r.S1 = next;

				int pos = startPos;
				byte last = (byte)refLit;
				for ( int k = 0; k < litLen; k++ )
				{
					byte b = (byte)RansReadRawBits( ref r, 8 );
					dst[pos] = b;
					int posCtx = 16 * (pos & dict.PosIdxMask);
					int upIdx = posCtx | (refLit >> 4);
					int loIdx = (refLit & 0xF) | (16 * ((b >> 4) | posCtx));
					UpdateCdf( dict.LitUpper[upIdx], 16, 15, 7, b >> 4 );
					UpdateCdf( dict.LitLower[loIdx], 16, 15, 6, b & 0xF );
					refLit = b;
					last = b;
					pos++;
				}
				dict.ReferenceLiteral = last;
				return;
			}
		}

		// Adaptive nibble-split literal decoding
		int curPos = startPos;
		int upCtx = (refLit >> 4) | (16 * (curPos & dict.PosIdxMask));
		int curUpper = RansRead( ref r, dict.LitUpper[upCtx], 16, 15, 7 );
		int posMask16 = 16 * dict.PosIdxMask;

		for ( int k = 0; k < litLen - 1; k++ )
		{
			upCtx = curUpper + (posMask16 & (upCtx + 16));
			int loCtx = (refLit & 0xF) | (16 * (curUpper | (16 * (curPos & dict.PosIdxMask))));
			RansReadPair( ref r,
				dict.LitLower[loCtx], 16, 15, 6,
				dict.LitUpper[upCtx], 16, 15, 7,
				out int curLower, out int nextUpper );
			byte b = (byte)(curLower | (curUpper << 4));
			dst[curPos] = b;
			curPos++;
			refLit = b;
			curUpper = nextUpper;
		}

		int finalLoCtx = (refLit & 0xF) | (16 * (curUpper | (16 * (curPos & dict.PosIdxMask))));
		int finalLower = RansRead( ref r, dict.LitLower[finalLoCtx], 16, 15, 6 );
		byte finalByte = (byte)(finalLower | (curUpper << 4));
		dst[curPos] = finalByte;
		dict.ReferenceLiteral = finalByte;
	}

	private static int DecompressCodeLens( int numItems, byte[] stream, int byteOffset, int skipBits, int maxCodeLen, byte[] outLens )
	{
		Span<ushort> startCode = stackalloc ushort[8];
		startCode[0] = 0;
		for ( int i = 1; i < 8; i++ )
			startCode[i] = 0xFFFF;

		Span<byte> symTab = stackalloc byte[128];
		Span<byte> bitTab = stackalloc byte[128];

		ulong bits = ReadU64( stream, byteOffset ) >> skipBits;
		for ( int sym = 0; sym <= maxCodeLen; sym++ )
		{
			int len = (int)(bits & 7UL);
			bits >>= 3;
			if ( len != 0 )
			{
				ushort code = startCode[len];
				startCode[len] = 0xFFFF;
				if ( code == 0xFFFF )
				{
					int j = len - 1;
					while ( startCode[j] == 0xFFFF ) j--;
					code = startCode[j];
					startCode[j] = 0xFFFF;
					int step = 1 << j;
					while ( j != len )
					{
						j++;
						startCode[j] = (ushort)(code + step);
						step <<= 1;
					}
				}
				int stride = 1 << len;
				while ( code < 128 )
				{
					symTab[code] = (byte)sym;
					bitTab[code] = (byte)len;
					code += (ushort)stride;
				}
			}
		}

		int totalBits = skipBits + 3 * (maxCodeLen + 1);
		int bitOff = totalBits & 7;
		int curByte = byteOffset + (totalBits >> 3);

		if ( startCode[0] != 0 )
		{
			ulong w = ReadU64( stream, curByte ) >> bitOff;
			for ( int i = 0; i < numItems; i++ )
			{
				int idx = (int)(w & 0x7FUL);
				byte nb = bitTab[idx];
				outLens[i] = symTab[idx];
				bitOff += nb;
				w >>= nb;
				if ( (i & 7) == 7 )
				{
					curByte += bitOff >> 3;
					bitOff &= 7;
					w = ReadU64( stream, curByte ) >> bitOff;
				}
			}
		}
		else
		{
			byte uniformLen = (byte)(31 - BitOperations.LeadingZeroCount( (uint)numItems ));
			Array.Fill( outLens, uniformLen, 0, numItems );
		}

		return bitOff + 8 * (curByte - byteOffset) - skipBits;
	}

	private static void InitDictForLiterals( Dict dict, byte[] initLitLens )
	{
		int posCount = dict.PosIdxMask + 1;
		Span<int> lowerProb = stackalloc int[17];
		int upperAccum = 0;

		for ( int hi = 0; hi < 16; hi++ )
		{
			int sum = 0;
			for ( int lo = 0; lo < 16; lo++ )
			{
				int p = 1 << (15 - initLitLens[16 * hi + lo]);
				lowerProb[lo] = p;
				sum += p;
			}
			lowerProb[16] = 0;

			int half = sum >> 1;
			int accum = 0;
			for ( int k = 0; k < 17; k++ )
			{
				ushort cdfVal = (ushort)((half + (accum << 15)) / sum);
				accum += lowerProb[k];
				for ( int p = 0; p < posCount; p++ )
				{
					int groupBase = 16 * (hi | (16 * (p & dict.PosIdxMask)));
					for ( int prevLo = 0; prevLo < 16; prevLo++ )
						dict.LitLower[groupBase | prevLo][k] = cdfVal;
				}
			}

			dict.LitUpper[0][hi] = (ushort)upperAccum;
			upperAccum += sum;
		}
		dict.LitUpper[0][16] = 0x8000;

		for ( int i = 1; i < dict.LitUpper.Length; i++ )
			Array.Copy( dict.LitUpper[0], dict.LitUpper[i], 17 );
	}
}
