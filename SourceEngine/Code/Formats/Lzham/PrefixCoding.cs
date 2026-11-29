// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal static class PrefixCoding
{
	public const int MaxExpectedCodeSize = 16;
	public const int MaxSupportedSyms = 1024;
	public const int MaxTableBits = 11;

	public static bool LimitMaxCodeSize( int numSyms, Span<byte> codeSizes, int maxCodeSize )
	{
		const int maxEverCodeSize = 34;

		if ( numSyms <= 0 || numSyms > MaxSupportedSyms || maxCodeSize < 1 || maxCodeSize > maxEverCodeSize )
			return false;

		Span<uint> numCodes = stackalloc uint[maxEverCodeSize + 1];
		numCodes.Clear();

		bool shouldLimit = false;

		for ( int i = 0; i < numSyms; i++ )
		{
			int c = codeSizes[i];
			numCodes[c]++;
			if ( c > maxCodeSize )
				shouldLimit = true;
		}

		if ( !shouldLimit )
			return true;

		Span<uint> nextSortedOfs = stackalloc uint[maxEverCodeSize + 1];
		uint ofs = 0;

		for ( int i = 1; i <= maxEverCodeSize; i++ )
		{
			nextSortedOfs[i] = ofs;
			ofs += numCodes[i];
		}

		if ( ofs < 2 || ofs > MaxSupportedSyms )
			return true;

		if ( ofs > (1U << maxCodeSize) )
			return false;

		for ( int i = maxCodeSize + 1; i <= maxEverCodeSize; i++ )
			numCodes[maxCodeSize] += numCodes[i];

		uint total = 0;
		for ( int i = maxCodeSize; i > 0; i-- )
			total += numCodes[i] << (maxCodeSize - i);

		if ( total == (1U << maxCodeSize) )
			return true;

		do
		{
			numCodes[maxCodeSize]--;

			int i;
			for ( i = maxCodeSize - 1; i > 0; i-- )
			{
				if ( numCodes[i] == 0 )
					continue;

				numCodes[i]--;
				numCodes[i + 1] += 2;
				break;
			}

			if ( i == 0 )
				return false;

			total--;
		}
		while ( total != (1U << maxCodeSize) );

		Span<byte> newCodeSizes = stackalloc byte[MaxSupportedSyms];
		int cursor = 0;
		for ( int i = 1; i <= maxCodeSize; i++ )
		{
			uint count = numCodes[i];
			if ( count == 0 )
				continue;

			newCodeSizes.Slice( cursor, (int)count ).Fill( (byte)i );
			cursor += (int)count;
		}

		for ( int i = 0; i < numSyms; i++ )
		{
			int c = codeSizes[i];
			if ( c == 0 )
				continue;

			uint nextOfs = nextSortedOfs[c];
			nextSortedOfs[c] = nextOfs + 1;
			codeSizes[i] = newCodeSizes[(int)nextOfs];
		}

		return true;
	}

	public static bool GenerateCodes( int numSyms, ReadOnlySpan<byte> codeSizes, Span<ushort> codes )
	{
		Span<uint> numCodes = stackalloc uint[MaxExpectedCodeSize + 1];
		numCodes.Clear();

		for ( int i = 0; i < numSyms; i++ )
			numCodes[codeSizes[i]]++;

		uint code = 0;
		Span<uint> nextCode = stackalloc uint[MaxExpectedCodeSize + 1];
		nextCode[0] = 0;

		for ( int bits = 1; bits <= MaxExpectedCodeSize; bits++ )
		{
			code = (code + numCodes[bits - 1]) << 1;
			nextCode[bits] = code;
		}

		for ( int i = 0; i < numSyms; i++ )
		{
			int len = codeSizes[i];
			if ( len != 0 )
			{
				codes[i] = (ushort)nextCode[len];
				nextCode[len]++;
			}
		}

		return true;
	}

	internal sealed class DecoderTables
	{
		public uint NumSyms;
		public uint TotalUsedSyms;
		public uint TableBits;
		public uint TableShift;
		public uint TableMaxCode;
		public uint DecodeStartCodeSize;
		public byte MinCodeSize;
		public byte MaxCodeSize;
		public readonly uint[] MaxCodes = new uint[MaxExpectedCodeSize + 1];
		public readonly int[] ValPointers = new int[MaxExpectedCodeSize + 1];
		public uint[] Lookup = Array.Empty<uint>();
		public ushort[] SortedSymbolOrder = Array.Empty<ushort>();

		public void Clear()
		{
			Array.Clear( MaxCodes );
			Array.Clear( ValPointers );
			NumSyms = 0;
			TotalUsedSyms = 0;
			TableBits = 0;
			TableShift = 0;
			TableMaxCode = 0;
			DecodeStartCodeSize = 0;
			MinCodeSize = 0;
			MaxCodeSize = 0;
			Lookup = Array.Empty<uint>();
			SortedSymbolOrder = Array.Empty<ushort>();
		}

		public uint GetUnshiftedMaxCode( int len )
		{
			uint k = MaxCodes[len - 1];
			if ( k == 0 )
				return uint.MaxValue;
			return (k - 1) >> (16 - len);
		}

		public void CopyFrom( DecoderTables other )
		{
			NumSyms = other.NumSyms;
			TotalUsedSyms = other.TotalUsedSyms;
			TableBits = other.TableBits;
			TableShift = other.TableShift;
			TableMaxCode = other.TableMaxCode;
			DecodeStartCodeSize = other.DecodeStartCodeSize;
			MinCodeSize = other.MinCodeSize;
			MaxCodeSize = other.MaxCodeSize;
			Array.Copy( other.MaxCodes, MaxCodes, MaxCodes.Length );
			Array.Copy( other.ValPointers, ValPointers, ValPointers.Length );
			Lookup = other.Lookup.Length == 0 ? Array.Empty<uint>() : other.Lookup.ToArray();
			SortedSymbolOrder = other.SortedSymbolOrder.Length == 0 ? Array.Empty<ushort>() : other.SortedSymbolOrder.ToArray();
		}
	}

	public static bool GenerateDecoderTables( int numSyms, ReadOnlySpan<byte> codeSizes, DecoderTables tables, int tableBits )
	{
		if ( numSyms <= 0 || numSyms > MaxSupportedSyms || tableBits > MaxTableBits )
			return false;

		tables.NumSyms = (uint)numSyms;

		Span<uint> numCodes = stackalloc uint[MaxExpectedCodeSize + 1];
		numCodes.Clear();

		for ( int i = 0; i < numSyms; i++ )
		{
			int c = codeSizes[i];
			if ( c > MaxExpectedCodeSize )
				return false;
			numCodes[c]++;
		}

		Span<uint> minCodes = stackalloc uint[MaxExpectedCodeSize];
		minCodes.Clear();

		Span<uint> sortedPositions = stackalloc uint[MaxExpectedCodeSize + 1];
		sortedPositions.Clear();

		uint nextCode = 0;
		uint totalUsedSyms = 0;
		uint maxCodeSize = 0;
		uint minCodeSize = uint.MaxValue;

		for ( int i = 1; i <= MaxExpectedCodeSize; i++ )
		{
			uint n = numCodes[i];
			if ( n == 0 )
			{
				tables.MaxCodes[i - 1] = 0;
			}
			else
			{
				minCodeSize = Math.Min( minCodeSize, (uint)i );
				maxCodeSize = Math.Max( maxCodeSize, (uint)i );

				minCodes[i - 1] = nextCode;

				uint maxCode = nextCode + n - 1;
				tables.MaxCodes[i - 1] = 1 + ( (maxCode << (16 - i)) | (uint)( (1 << (16 - i)) - 1 ) );
				tables.ValPointers[i - 1] = (int)totalUsedSyms;

				sortedPositions[i] = totalUsedSyms;

				nextCode += n;
				totalUsedSyms += n;
			}

			nextCode <<= 1;
		}

		if ( totalUsedSyms == 0 )
			return false;

		tables.TotalUsedSyms = totalUsedSyms;
		tables.MinCodeSize = (byte)minCodeSize;
		tables.MaxCodeSize = (byte)maxCodeSize;

		if ( tables.SortedSymbolOrder.Length != totalUsedSyms )
			tables.SortedSymbolOrder = new ushort[totalUsedSyms];

		for ( int i = 0; i < numSyms; i++ )
		{
			int c = codeSizes[i];
			if ( c == 0 )
				continue;

			uint sortedPos = sortedPositions[c]++;
			tables.SortedSymbolOrder[sortedPos] = (ushort)i;
		}

		if ( tableBits <= tables.MinCodeSize )
			tableBits = 0;
		tables.TableBits = (uint)tableBits;

		if ( tableBits > 0 )
		{
			int tableSize = 1 << tableBits;
			if ( tables.Lookup.Length != tableSize )
				tables.Lookup = new uint[tableSize];

			Array.Fill( tables.Lookup, uint.MaxValue );

			for ( int codeSize = 1; codeSize <= tableBits; codeSize++ )
			{
				uint n = numCodes[codeSize];
				if ( n == 0 )
					continue;

				int fillsize = tableBits - codeSize;
				int fillnum = 1 << fillsize;

				uint minCode = minCodes[codeSize - 1];
				uint maxCode = tables.GetUnshiftedMaxCode( codeSize );
				int valPtr = tables.ValPointers[codeSize - 1];

				for ( uint code = minCode; code <= maxCode; code++ )
				{
					int sym = tables.SortedSymbolOrder[valPtr + (int)(code - minCode)];
					for ( int j = 0; j < fillnum; j++ )
					{
						uint t = (code << fillsize) | (uint)j;
						tables.Lookup[t] = (uint)sym | (uint)(codeSize << 16);
					}
				}
			}
		}
		else
		{
			tables.Lookup = Array.Empty<uint>();
		}

		for ( int i = 0; i < MaxExpectedCodeSize; i++ )
			tables.ValPointers[i] -= (int)minCodes[i];

		tables.TableMaxCode = 0;
		tables.DecodeStartCodeSize = tables.MinCodeSize;

		if ( tableBits > 0 )
		{
			int i;
			for ( i = tableBits; i >= 1; i-- )
			{
				if ( numCodes[i] != 0 )
				{
					tables.TableMaxCode = tables.MaxCodes[i - 1];
					break;
				}
			}

		if ( i >= 1 )
			{
				int decodeStart = tableBits + 1;
				for ( i = tableBits + 1; i <= maxCodeSize; i++ )
				{
					if ( numCodes[i] != 0 )
					{
						decodeStart = i;
						break;
					}
				}

				tables.DecodeStartCodeSize = (uint)decodeStart;
			}
		}

		tables.MaxCodes[MaxExpectedCodeSize] = uint.MaxValue;
		tables.ValPointers[MaxExpectedCodeSize] = 0xFFFFF;
		tables.TableShift = tables.TableBits != 0 ? 32u - tables.TableBits : 0;

		return true;
	}
}
