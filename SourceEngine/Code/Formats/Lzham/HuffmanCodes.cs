// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace Compression.Lzham;

internal static class HuffmanCodes
{
	public const int MaxSupportedSymbols = 1024;
	private const int MaxInternalNodes = MaxSupportedSymbols;
	private const int SymbolArraySize = MaxSupportedSymbols + 1 + MaxInternalNodes;

	// Own pools: the shared ArrayPool is outside the s&box whitelist.
	[Sandbox.SkipHotload] private static readonly ArrayPool<SymFreq> SymPool = ArrayPool<SymFreq>.Create();
	[Sandbox.SkipHotload] private static readonly ArrayPool<int> IntPool = ArrayPool<int>.Create();

	private struct SymFreq
	{
		public uint Frequency;
		public ushort Left;
		public ushort Right;
	}

	public static bool Generate(ReadOnlySpan<ushort> frequencies, Span<byte> codeSizes, out uint maxCodeSize, out uint totalFrequency)
	{
		maxCodeSize = 0;
		totalFrequency = 0;

		if (frequencies.Length == 0 || frequencies.Length > MaxSupportedSymbols)
			return false;

		var symBuffer0 = SymPool.Rent(SymbolArraySize);
		var symBuffer1 = SymPool.Rent(SymbolArraySize);
		var scratchLengths = IntPool.Rent(MaxSupportedSymbols);

		try
		{
			var syms0 = symBuffer0.AsSpan(0, SymbolArraySize);
			var syms1 = symBuffer1.AsSpan(0, SymbolArraySize);

			syms0.Clear();
			syms1.Clear();
			codeSizes.Clear();

			int numUsed = 0;

			for (int i = 0; i < frequencies.Length; i++)
			{
				uint freq = frequencies[i];

				if (freq == 0)
				{
					codeSizes[i] = 0;
					continue;
				}

				totalFrequency += freq;

				ref var entry = ref syms0[numUsed++];
				entry.Left = (ushort)i;
				entry.Right = ushort.MaxValue;
				entry.Frequency = freq;
			}

			if (numUsed == 0)
				return false;

			if (numUsed == 1)
			{
				codeSizes[syms0[0].Left] = 1;
				maxCodeSize = 1;
				return true;
			}

			var sorted = RadixSort(numUsed, syms0, syms1);

			var lengths = scratchLengths.AsSpan(0, numUsed);
			for (int i = 0; i < numUsed; i++)
				lengths[i] = (int)sorted[i].Frequency;

			CalculateMinimumRedundancy(lengths, numUsed);

			uint localMax = 0;
			for (int i = 0; i < numUsed; i++)
			{
				uint len = (uint)lengths[i];
				localMax = Math.Max(localMax, len);
				codeSizes[sorted[i].Left] = (byte)len;
			}

			maxCodeSize = localMax;
			return true;
		}
		finally
		{
			SymPool.Return(symBuffer0, clearArray: true);
			SymPool.Return(symBuffer1, clearArray: true);
			IntPool.Return(scratchLengths, clearArray: true);
		}
	}

	private static Span<SymFreq> RadixSort(int count, Span<SymFreq> source, Span<SymFreq> scratch)
	{
		const int maxPasses = 2;
		Span<int> histogram = stackalloc int[256 * maxPasses];
		histogram.Clear();

		int pairs = count & ~1;
		int i = 0;
			for (; i < pairs; i += 2)
			{
				uint freq0 = source[i].Frequency;
				uint freq1 = source[i + 1].Frequency;

				histogram[(int)(freq0 & 0xFF)]++;
				histogram[256 + ((int)(freq0 >> 8) & 0xFF)]++;

				histogram[(int)(freq1 & 0xFF)]++;
				histogram[256 + ((int)(freq1 >> 8) & 0xFF)]++;
		}

			if ((count & 1) != 0)
			{
				uint freq = source[i].Frequency;
				histogram[(int)(freq & 0xFF)]++;
				histogram[256 + ((int)(freq >> 8) & 0xFF)]++;
		}

		var current = source;
		var next = scratch;

		int totalPasses = histogram[256] == count ? 1 : maxPasses;

			Span<int> offsets = stackalloc int[256];

			for (int pass = 0; pass < totalPasses; pass++)
			{
				int histOffset = pass << 8;
				offsets.Clear();
				int running = 0;
				for (int j = 0; j < 256; j++)
			{
				offsets[j] = running;
				running += histogram[histOffset + j];
			}

			int shift = pass << 3;
			i = 0;
			for (; i < pairs; i += 2)
			{
				uint c0 = current[i].Frequency;
				uint c1 = current[i + 1].Frequency;
				if (pass != 0)
				{
					c0 >>= 8;
					c1 >>= 8;
				}

				int bucket0 = (int)(c0 & 0xFF);
				int bucket1 = (int)(c1 & 0xFF);

				if (bucket0 == bucket1)
				{
					int dst0 = offsets[bucket0];
					offsets[bucket0] = dst0 + 2;
					next[dst0] = current[i];
					next[dst0 + 1] = current[i + 1];
				}
				else
				{
					int dst0 = offsets[bucket0]++;
					int dst1 = offsets[bucket1]++;
					next[dst0] = current[i];
					next[dst1] = current[i + 1];
				}
			}

			if ((count & 1) != 0)
			{
				uint c = current[i].Frequency >> shift;
				int bucket = (int)(c & 0xFF);
				int dst = offsets[bucket]++;
				next[dst] = current[i];
			}

			var temp = current;
			current = next;
			next = temp;
		}

#if DEBUG
		uint prev = 0;
		for (i = 0; i < count; i++)
		{
			if (i != 0 && current[i].Frequency < prev)
				throw new InvalidOperationException("Huffman sort failed to order frequencies.");
			prev = current[i].Frequency;
		}
#endif

		return current.Slice(0, count);
	}

	private static void CalculateMinimumRedundancy(Span<int> lengths, int count)
	{
		if (count == 0)
			return;
		if (count == 1)
		{
			lengths[0] = 0;
			return;
		}

		lengths[0] += lengths[1];
		int root = 0;
		int leaf = 2;
		int next;

		for (next = 1; next < count - 1; next++)
		{
			if (leaf >= count || lengths[root] < lengths[leaf])
			{
				lengths[next] = lengths[root];
				lengths[root++] = next;
			}
			else
			{
				lengths[next] = lengths[leaf++];
			}

			if (leaf >= count || (root < next && lengths[root] < lengths[leaf]))
			{
				lengths[next] += lengths[root];
				lengths[root++] = next;
			}
			else
			{
				lengths[next] += lengths[leaf++];
			}
		}

		lengths[count - 2] = 0;
		for (next = count - 3; next >= 0; next--)
			lengths[next] = lengths[lengths[next]] + 1;

		int available = 1;
		int used = 0;
		int depth = 0;
		root = count - 2;
		next = count - 1;

		while (available > 0)
		{
			while (root >= 0 && lengths[root] == depth)
			{
				used++;
				root--;
			}

			while (available > used)
			{
				lengths[next--] = depth;
				available--;
			}

			available = used << 1;
			depth++;
			used = 0;
		}
	}
}
