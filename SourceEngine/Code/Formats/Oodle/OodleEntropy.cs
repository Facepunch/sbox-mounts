using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;

namespace Source1.Oodle;

internal struct BitReader
{
	public byte[] Buf;
	public int Pos;
	public int End;
	public uint Bits;
	public int BitPos;

	public BitReader( byte[] buf, int pos, int end )
	{
		Buf = buf;
		Pos = pos;
		End = end;
		Bits = 0;
		BitPos = 24;
	}

	public void Refill()
	{
		while ( BitPos > 0 )
		{
			if ( Pos < End )
				Bits |= (uint)Buf[Pos] << BitPos;
			BitPos -= 8;
			Pos++;
		}
	}

	public void RefillBackwards()
	{
		while ( BitPos > 0 )
		{
			Pos--;
			if ( Pos >= End )
				Bits |= (uint)Buf[Pos] << BitPos;
			BitPos -= 8;
		}
	}

	public bool ReadBit()
	{
		Refill();
		var r = Bits >> 31;
		Bits <<= 1;
		BitPos++;
		return r != 0;
	}

	public bool ReadBitNoRefill()
	{
		var r = Bits >> 31;
		Bits <<= 1;
		BitPos++;
		return r != 0;
	}

	public int ReadBitsNoRefill( int n )
	{
		var r = Bits >> (32 - n);
		Bits <<= n;
		BitPos += n;
		return (int)r;
	}

	public int ReadBitsNoRefillZero( int n )
	{
		var r = (Bits >> 1) >> (31 - n);
		Bits <<= n;
		BitPos += n;
		return (int)r;
	}

	public int ReadMoreThan24Bits( int n )
	{
		int rv;
		if ( n <= 24 )
		{
			rv = ReadBitsNoRefillZero( n );
		}
		else
		{
			rv = ReadBitsNoRefill( 24 ) << (n - 24);
			Refill();
			rv += ReadBitsNoRefill( n - 24 );
		}
		Refill();
		return rv;
	}

	public int ReadMoreThan24BitsB( int n )
	{
		int rv;
		if ( n <= 24 )
		{
			rv = ReadBitsNoRefillZero( n );
		}
		else
		{
			rv = ReadBitsNoRefill( 24 ) << (n - 24);
			RefillBackwards();
			rv += ReadBitsNoRefill( n - 24 );
		}
		RefillBackwards();
		return rv;
	}

	public int ReadDistance( int v )
	{
		uint w, m, rv;
		int n;
		if ( v < 0xF0 )
		{
			n = (v >> 4) + 4;
			w = BitOperations.RotateLeft( Bits | 1u, n );
			BitPos += n;
			m = (2u << n) - 1u;
			Bits = w & ~m;
			rv = ((w & m) << 4) + (uint)(v & 0xF) - 248u;
		}
		else
		{
			n = v - 0xF0 + 4;
			w = BitOperations.RotateLeft( Bits | 1u, n );
			BitPos += n;
			m = (2u << n) - 1u;
			Bits = w & ~m;
			rv = 8322816u + ((w & m) << 12);
			Refill();
			rv += Bits >> 20;
			BitPos += 12;
			Bits <<= 12;
		}
		Refill();
		return (int)rv;
	}

	public int ReadDistanceB( int v )
	{
		uint w, m, rv;
		int n;
		if ( v < 0xF0 )
		{
			n = (v >> 4) + 4;
			w = BitOperations.RotateLeft( Bits | 1u, n );
			BitPos += n;
			m = (2u << n) - 1u;
			Bits = w & ~m;
			rv = ((w & m) << 4) + (uint)(v & 0xF) - 248u;
		}
		else
		{
			n = v - 0xF0 + 4;
			w = BitOperations.RotateLeft( Bits | 1u, n );
			BitPos += n;
			m = (2u << n) - 1u;
			Bits = w & ~m;
			rv = 8322816u + ((w & m) << 12);
			RefillBackwards();
			rv += Bits >> 20;
			BitPos += 12;
			Bits <<= 12;
		}
		RefillBackwards();
		return (int)rv;
	}

	public int ReadLength()
	{
		var n = LeadingZeros();
		if ( n > 12 )
			throw new InvalidDataException( "Oodle: invalid length leading zeros." );
		BitPos += n;
		Bits <<= n;
		Refill();
		n += 7;
		BitPos += n;
		var rv = (Bits >> (32 - n)) - 64u;
		Bits <<= n;
		Refill();
		return (int)rv;
	}

	public int ReadLengthB()
	{
		var n = LeadingZeros();
		if ( n > 12 )
			throw new InvalidDataException( "Oodle: invalid backward length leading zeros." );
		BitPos += n;
		Bits <<= n;
		RefillBackwards();
		n += 7;
		BitPos += n;
		var rv = (Bits >> (32 - n)) - 64u;
		Bits <<= n;
		RefillBackwards();
		return (int)rv;
	}

	public int ReadFluff( int numSymbols )
	{
		if ( numSymbols == 256 )
			return 0;

		var x = 257 - numSymbols;
		if ( x > numSymbols )
			x = numSymbols;

		x *= 2;
		var y = BitOperations.Log2( (uint)(x - 1) ) + 1;
		var v = Bits >> (32 - y);
		var z = (1u << y) - (uint)x;

		if ( (v >> 1) >= z )
		{
			Bits <<= y;
			BitPos += y;
			return (int)(v - z);
		}
		else
		{
			Bits <<= y - 1;
			BitPos += y - 1;
			return (int)(v >> 1);
		}
	}

	public int LeadingZeros() => BitOperations.LeadingZeroCount( Bits );
}

internal struct BitReader2
{
	public byte[] Buf;
	public int Pos;
	public int End;
	public int BitPos;
}

internal readonly struct HuffRange
{
	public readonly ushort Symbol;
	public readonly ushort Num;

	public HuffRange( ushort symbol, ushort num )
	{
		Symbol = symbol;
		Num = num;
	}
}

internal sealed class HuffRevLut
{
	public readonly byte[] Bits2Len = new byte[2048];
	public readonly byte[] Bits2Sym = new byte[2048];

	private static readonly ushort[] Rev11 = CreateRev11();

	private static ushort[] CreateRev11()
	{
		var table = new ushort[2048];
		for ( var i = 0; i < 2048; i++ )
		{
			int v = i, r = 0;
			for ( var b = 0; b < 11; b++ )
			{
				r = (r << 1) | (v & 1);
				v >>= 1;
			}
			table[i] = (ushort)r;
		}
		return table;
	}

	public static readonly int[] BasePrefix = [0x0, 0x0, 0x2, 0x6, 0xE, 0x1E, 0x3E, 0x7E, 0xFE, 0x1FE, 0x2FE, 0x3FE];

	public static HuffRevLut Make( ReadOnlySpan<int> prefixCur, ReadOnlySpan<byte> syms )
	{
		var lenLut = new byte[2048];
		var symLut = new byte[2048];
		var currslot = 0;
		for ( byte i = 1; i < 11; i++ )
		{
			int start = BasePrefix[i], cur = prefixCur[i];
			var count = cur - start;
			if ( count != 0 )
			{
				var stepsize = 1 << (11 - i);
				var numToSet = count << (11 - i);
				if ( currslot + numToSet > 2048 )
					throw new InvalidDataException( "Oodle: Huffman LUT overflow." );
				lenLut.AsSpan( currslot, numToSet ).Fill( i );
				for ( var j = 0; j < count; j++ )
					symLut.AsSpan( currslot + stepsize * j, stepsize ).Fill( syms[start + j] );
				currslot += numToSet;
			}
		}
		if ( prefixCur[11] - BasePrefix[11] != 0 )
		{
			var numToSet = prefixCur[11] - BasePrefix[11];
			if ( currslot + numToSet > 2048 )
				throw new InvalidDataException( "Oodle: Huffman LUT overflow at length 11." );
			lenLut.AsSpan( currslot, numToSet ).Fill( 11 );
			syms.Slice( BasePrefix[11], numToSet ).CopyTo( symLut.AsSpan( currslot, numToSet ) );
			currslot += numToSet;
		}
		if ( currslot != 2048 )
			throw new InvalidDataException( $"Oodle: Huffman LUT incomplete ({currslot}/2048)." );

		var lut = new HuffRevLut();
		var rev = Rev11;
		for ( var i = 0; i < 2048; i++ )
		{
			var r = rev[i];
			lut.Bits2Len[i] = lenLut[r];
			lut.Bits2Sym[i] = symLut[r];
		}
		return lut;
	}

	public static void DecodeBytes( byte[] srcBuf, int src, int srcMid, int srcEnd, byte[] dstBuf, int dst, int dstEnd, HuffRevLut lut )
	{
		var srcMidOrg = srcMid;
		uint srcBits = 0, srcMidBits = 0, srcEndBits = 0;
		int srcBitpos = 0, srcMidBitpos = 0, srcEndBitpos = 0;
		var bits2len = lut.Bits2Len;
		var bits2sym = lut.Bits2Sym;

		if ( src > srcMid )
			throw new InvalidDataException( "Oodle: Huffman stream pointer mismatch." );

		if ( (srcEnd - srcMid) >= 4 && (dstEnd - dst) >= 6 )
		{
			dstEnd -= 5;
			srcEnd -= 4;

			while ( dst < dstEnd && src <= srcMid && srcMid <= srcEnd )
			{
				srcBits |= BinaryPrimitives.ReadUInt32LittleEndian( srcBuf.AsSpan( src ) ) << srcBitpos;
				src += (31 - srcBitpos) >> 3;

				srcEndBits |= BinaryPrimitives.ReadUInt32BigEndian( srcBuf.AsSpan( srcEnd ) ) << srcEndBitpos;
				srcEnd -= (31 - srcEndBitpos) >> 3;

				srcMidBits |= BinaryPrimitives.ReadUInt32LittleEndian( srcBuf.AsSpan( srcMid ) ) << srcMidBitpos;
				srcMid += (31 - srcMidBitpos) >> 3;

				srcBitpos |= 0x18;
				srcEndBitpos |= 0x18;
				srcMidBitpos |= 0x18;

				var k = (int)(srcBits & 0x7FF);
				var n = bits2len[k];
				srcBits >>= n;
				srcBitpos -= n;
				dstBuf[dst] = bits2sym[k];

				k = (int)(srcEndBits & 0x7FF);
				n = bits2len[k];
				srcEndBits >>= n;
				srcEndBitpos -= n;
				dstBuf[dst + 1] = bits2sym[k];

				k = (int)(srcMidBits & 0x7FF);
				n = bits2len[k];
				srcMidBits >>= n;
				srcMidBitpos -= n;
				dstBuf[dst + 2] = bits2sym[k];

				k = (int)(srcBits & 0x7FF);
				n = bits2len[k];
				srcBits >>= n;
				srcBitpos -= n;
				dstBuf[dst + 3] = bits2sym[k];

				k = (int)(srcEndBits & 0x7FF);
				n = bits2len[k];
				srcEndBits >>= n;
				srcEndBitpos -= n;
				dstBuf[dst + 4] = bits2sym[k];

				k = (int)(srcMidBits & 0x7FF);
				n = bits2len[k];
				srcMidBits >>= n;
				srcMidBitpos -= n;
				dstBuf[dst + 5] = bits2sym[k];

				dst += 6;
			}
			dstEnd += 5;

			src -= srcBitpos >> 3;
			srcBitpos &= 7;

			srcEnd += 4 + (srcEndBitpos >> 3);
			srcEndBitpos &= 7;

			srcMid -= srcMidBitpos >> 3;
			srcMidBitpos &= 7;
		}

		while ( dst < dstEnd )
		{
			if ( (srcMid - src) <= 1 )
			{
				if ( (srcMid - src) == 1 )
					srcBits |= (uint)srcBuf[src] << srcBitpos;
			}
			else
			{
				srcBits |= (uint)BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( src ) ) << srcBitpos;
			}
			var k = (int)(srcBits & 0x7FF);
			var n = bits2len[k];
			srcBitpos -= n;
			srcBits >>= n;
			dstBuf[dst++] = bits2sym[k];
			src += (7 - srcBitpos) >> 3;
			srcBitpos &= 7;

			if ( dst < dstEnd )
			{
				if ( (srcEnd - srcMid) <= 1 )
				{
					if ( (srcEnd - srcMid) == 1 )
					{
						uint mid = srcBuf[srcMid];
						srcEndBits |= mid << srcEndBitpos;
						srcMidBits |= mid << srcMidBitpos;
					}
				}
				else
				{
					uint v = BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( srcEnd - 2 ) );
					srcEndBits |= (((v >> 8) | (v << 8)) & 0xFFFFu) << srcEndBitpos;
					srcMidBits |= (uint)BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( srcMid ) ) << srcMidBitpos;
				}
				k = (int)(srcEndBits & 0x7FF);
				dstBuf[dst++] = bits2sym[k];
				n = bits2len[k];
				srcEndBitpos -= n;
				srcEndBits >>= n;
				srcEnd -= (7 - srcEndBitpos) >> 3;
				srcEndBitpos &= 7;

				if ( dst < dstEnd )
				{
					k = (int)(srcMidBits & 0x7FF);
					dstBuf[dst++] = bits2sym[k];
					n = bits2len[k];
					srcMidBitpos -= n;
					srcMidBits >>= n;
					srcMid += (7 - srcMidBitpos) >> 3;
					srcMidBitpos &= 7;
				}
			}

			if ( src > srcMid || srcMid > srcEnd )
				throw new InvalidDataException( "Oodle: Huffman tail pointer overflow." );
		}

		if ( src != srcMidOrg || srcEnd != srcMid )
			throw new InvalidDataException( "Oodle: Huffman stream did not terminate cleanly." );
	}
}

internal struct TansLutEnt
{
	public uint X;
	public byte BitsX;
	public byte Symbol;
	public ushort W;
}

internal sealed class TansData
{
	public int AUsed;
	public int BUsed;
	public readonly byte[] A = new byte[256];
	public readonly uint[] B = new uint[256];
}

internal sealed class TansDecoder
{
	public TansLutEnt[] Lut;
	public byte[] SrcBuf;
	public byte[] DstBuf;
	public int Dst;
	public int DstEnd;
	public int PtrF;
	public int PtrB;
	public ulong BitsF;
	public ulong BitsB;
	public int BitPosF;
	public int BitPosB;
	public readonly int[] State = new int[5];

	public void Decode()
	{
		if ( PtrF > PtrB )
			throw new InvalidDataException( "Oodle: TANS pointer mismatch." );

		var step = 0;
		while ( Dst < DstEnd )
		{
			if ( step < 5 )
			{
				if ( (step & 1) == 0 )
					ForwardBits();
				ForwardRound( step );
			}
			else
			{
				if ( (step & 1) == 1 )
					BackwardBits();
				BackwardRound( step - 5 );
			}
			step = (step + 1) % 10;
		}

		if ( PtrB + (BitPosF >> 3) + (BitPosB >> 3) != PtrF )
			throw new InvalidDataException( "Oodle: TANS pointers did not meet." );

		var statesOr = State[0] | State[1] | State[2] | State[3] | State[4];
		if ( (statesOr & ~0xFF) != 0 )
			throw new InvalidDataException( "Oodle: invalid TANS final state." );

		for ( var i = 0; i < 5; i++ )
			DstBuf[DstEnd + i] = (byte)State[i];
	}

	private static uint ReadU32LePadded( byte[] buf, int pos )
	{
		if ( pos + 4 <= buf.Length )
			return BinaryPrimitives.ReadUInt32LittleEndian( buf.AsSpan( pos ) );
		uint v = 0;
		for ( var i = 0; i < 4 && pos + i < buf.Length; i++ )
			v |= (uint)buf[pos + i] << (i * 8);
		return v;
	}

	private void ForwardBits()
	{
		BitsF |= (ulong)ReadU32LePadded( SrcBuf, PtrF ) << BitPosF;
		PtrF += (31 - BitPosF) >> 3;
		BitPosF |= 24;
	}

	private void ForwardRound( int i )
	{
		ref readonly var e = ref Lut[State[i]];
		DstBuf[Dst++] = e.Symbol;
		BitPosF -= e.BitsX;
		State[i] = (int)(BitsF & e.X) + e.W;
		BitsF >>= e.BitsX;
	}

	private void BackwardBits()
	{
		BitsB |= (ulong)BinaryPrimitives.ReadUInt32BigEndian( SrcBuf.AsSpan( PtrB - 4 ) ) << BitPosB;
		PtrB -= (31 - BitPosB) >> 3;
		BitPosB |= 24;
	}

	private void BackwardRound( int i )
	{
		ref readonly var e = ref Lut[State[i]];
		DstBuf[Dst++] = e.Symbol;
		BitPosB -= e.BitsX;
		State[i] = (int)(BitsB & e.X) + e.W;
		BitsB >>= e.BitsX;
	}

	public static TansLutEnt[] InitLut( TansData tansData, int lBits )
	{
		var pointers = new int[4];
		var l = 1 << lBits;
		var aUsed = tansData.AUsed;
		var slotsLeft = l - aUsed;

		var sa = slotsLeft >> 2;
		var sb = sa;
		if ( (slotsLeft & 3) > 0 ) sb++;
		pointers[1] = sb;
		sb += sa;
		if ( (slotsLeft & 3) > 1 ) sb++;
		pointers[2] = sb;
		sb += sa;
		if ( (slotsLeft & 3) > 2 ) sb++;
		pointers[3] = sb;

		var lut = new TansLutEnt[l];
		for ( var i = 0; i < aUsed; i++ )
		{
			ref var le = ref lut[slotsLeft + i];
			le.W = 0;
			le.BitsX = (byte)lBits;
			le.X = (uint)((1 << lBits) - 1);
			le.Symbol = tansData.A[i];
		}

		var weightsSum = 0;
		for ( var i = 0; i < tansData.BUsed; i++ )
		{
			var weight = (int)(tansData.B[i] & 0xFFFF);
			var symbol = (int)(tansData.B[i] >> 16);
			if ( weight > 4 )
			{
				var symBits = BitOperations.Log2( (uint)weight );
				var z = lBits - symBits;
				var le = new TansLutEnt
				{
					Symbol = (byte)symbol,
					BitsX = (byte)z,
					X = (uint)((1 << z) - 1),
					W = (ushort)((l - 1) & (weight << z)),
				};
				var whatToAdd = (ushort)(1 << z);
				var x = (1 << (symBits + 1)) - weight;

				for ( var j = 0; j < 4; j++ )
				{
					var dst = pointers[j];
					var y = (weight + ((weightsSum - j - 1) & 3)) >> 2;
					if ( x >= y )
					{
						for ( var k = 0; k < y; k++ )
						{
							lut[dst++] = le;
							le.W += whatToAdd;
						}
						x -= y;
					}
					else
					{
						for ( var k = 0; k < x; k++ )
						{
							lut[dst++] = le;
							le.W += whatToAdd;
						}
						z--;
						whatToAdd >>= 1;
						le.BitsX = (byte)z;
						le.W = 0;
						le.X >>= 1;
						for ( var k = 0; k < y - x; k++ )
						{
							lut[dst++] = le;
							le.W += whatToAdd;
						}
						x = weight;
					}
					pointers[j] = dst;
				}
			}
			else
			{
				var bits = (uint)(((1 << weight) - 1) << (weightsSum & 3));
				bits |= bits >> 4;
				var ww = weight;
				for ( var k = 0; k < weight; k++ )
				{
					var idx = BitOperations.TrailingZeroCount( bits );
					bits &= bits - 1;
					var dst = pointers[idx]++;
					var weightBits = BitOperations.Log2( (uint)ww );
					lut[dst] = new TansLutEnt
					{
						Symbol = (byte)symbol,
						BitsX = (byte)(lBits - weightBits),
						X = (uint)((1 << (lBits - weightBits)) - 1),
						W = (ushort)((l - 1) & (ww << (lBits - weightBits))),
					};
					ww++;
				}
			}
			weightsSum += weight;
		}
		return lut;
	}

	public static TansData DecodeTable( ref BitReader bits, int lBits )
	{
		var tansData = new TansData();
		bits.Refill();
		if ( bits.ReadBitNoRefill() )
		{
			var q = bits.ReadBitsNoRefill( 3 );
			var numSymbols = bits.ReadBitsNoRefill( 8 ) + 1;
			if ( numSymbols < 2 )
				throw new InvalidDataException( "Oodle: invalid TANS symbol count." );
			var fluff = bits.ReadFluff( numSymbols );
			var totalRice = numSymbols + fluff;
			var rice = new byte[512 + 16];

			var br2 = new BitReader2
			{
				Buf = bits.Buf,
				Pos = bits.Pos - ((24 - bits.BitPos + 7) >> 3),
				End = bits.End,
				BitPos = (bits.BitPos - 24) & 7,
			};

			OodleDecompressor.DecodeGolombRiceLengths( rice.AsSpan( 0, totalRice ), ref br2 );

			bits.BitPos = 24;
			bits.Pos = br2.Pos;
			bits.Bits = 0;
			bits.Refill();
			bits.Bits <<= br2.BitPos;
			bits.BitPos += br2.BitPos;

			var ranges = OodleDecompressor.ConvertToRanges( numSymbols, fluff, rice, ref bits );
			bits.Refill();

			var l = 1 << lBits;
			var riceIdx = 0;
			var average = 6;
			var somesum = 0;
			int aUsed = 0, bUsed = 0;

			foreach ( var ri in ranges )
			{
				int symbol = ri.Symbol;
				for ( var i = 0; i < ri.Num; i++ )
				{
					bits.Refill();
					var nextra = rice[riceIdx++] + q;
					if ( nextra > 15 )
						throw new InvalidDataException( "Oodle: TANS extra bits overflow." );
					var v = bits.ReadBitsNoRefillZero( nextra ) + (1 << nextra) - (1 << q);

					var avgDiv4 = average >> 2;
					var limit = 2 * avgDiv4;
					if ( v <= limit )
						v = avgDiv4 + ((int)((uint)v >> 1) ^ -(v & 1));
					if ( limit > v )
						limit = v;
					v++;
					average += limit - avgDiv4;
					if ( v == 1 )
						tansData.A[aUsed++] = (byte)symbol;
					else if ( v >= 2 )
						tansData.B[bUsed++] = (uint)((symbol << 16) + v);
					somesum += v;
					symbol++;
				}
			}
			tansData.AUsed = aUsed;
			tansData.BUsed = bUsed;
			if ( somesum != l )
				throw new InvalidDataException( $"Oodle: TANS weight sum mismatch ({somesum} != {l})." );
			return tansData;
		}
		else
		{
			var seen = new bool[256];
			var l = 1 << lBits;
			var count = bits.ReadBitsNoRefill( 3 ) + 1;
			var bitsPerSym = BitOperations.Log2( (uint)lBits ) + 1;
			var maxDeltaBits = bits.ReadBitsNoRefill( bitsPerSym );
			if ( maxDeltaBits == 0 || maxDeltaBits > lBits )
				throw new InvalidDataException( "Oodle: invalid TANS delta bits." );

			int aUsed = 0, bUsed = 0, weight = 0, totalWeights = 0;
			for ( var i = 0; i < count; i++ )
			{
				bits.Refill();
				var sym = bits.ReadBitsNoRefill( 8 );
				if ( seen[sym] )
					throw new InvalidDataException( "Oodle: duplicate TANS symbol." );
				var delta = bits.ReadBitsNoRefill( maxDeltaBits );
				weight += delta;
				if ( weight == 0 )
					throw new InvalidDataException( "Oodle: zero TANS weight." );
				seen[sym] = true;
				if ( weight == 1 )
					tansData.A[aUsed++] = (byte)sym;
				else
					tansData.B[bUsed++] = (uint)((sym << 16) + weight);
				totalWeights += weight;
			}

			bits.Refill();
			var lastSym = bits.ReadBitsNoRefill( 8 );
			if ( seen[lastSym] || l - totalWeights < weight || l - totalWeights <= 1 )
				throw new InvalidDataException( "Oodle: invalid final TANS symbol." );

			tansData.B[bUsed++] = (uint)((lastSym << 16) + (l - totalWeights));
			tansData.AUsed = aUsed;
			tansData.BUsed = bUsed;
			Array.Sort( tansData.A, 0, aUsed );
			Array.Sort( tansData.B, 0, bUsed );
			return tansData;
		}
	}
}
