// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;
using System.Buffers;

namespace Compression.Lzham;

internal static class PolarCodes
{
	public const int MaxSupportedSymbols = 1024;

	private struct PolarSymbol
	{
		public ushort Frequency;
		public ushort Symbol;
	}

	public static bool Generate(ReadOnlySpan<ushort> frequencies, Span<byte> codeSizes, out uint maxCodeSize, out uint totalFrequency)
	{
		maxCodeSize = 0;
		totalFrequency = 0;

		if (frequencies.Length == 0 || frequencies.Length > MaxSupportedSymbols)
			return false;

		var buffer0 = ArrayPool<PolarSymbol>.Shared.Rent(MaxSupportedSymbols);
		var buffer1 = ArrayPool<PolarSymbol>.Shared.Rent(MaxSupportedSymbols);

		try
		{
			var syms0 = buffer0.AsSpan(0, MaxSupportedSymbols);
			var syms1 = buffer1.AsSpan(0, MaxSupportedSymbols);

			int used = 0;
			codeSizes.Clear();

			for (int i = 0; i < frequencies.Length; i++)
			{
				ushort freq = frequencies[i];
				if (freq == 0)
				{
					codeSizes[i] = 0;
					continue;
				}

				totalFrequency += freq;

				ref var sym = ref syms0[used++];
				sym.Symbol = (ushort)i;
				sym.Frequency = freq;
			}

			if (used == 0)
				return false;

			if (used == 1)
			{
				codeSizes[syms0[0].Symbol] = 1;
				maxCodeSize = 1;
				return true;
			}

			var sorted = RadixSort(used, syms0, syms1);
			BuildPolarCodes(sorted, codeSizes, out maxCodeSize);
			return true;
		}
		finally
		{
			ArrayPool<PolarSymbol>.Shared.Return(buffer0, clearArray: true);
			ArrayPool<PolarSymbol>.Shared.Return(buffer1, clearArray: true);
		}
	}

		private static Span<PolarSymbol> RadixSort(int count, Span<PolarSymbol> src, Span<PolarSymbol> scratch)
		{
		const int passes = 2;
		Span<int> histogram = stackalloc int[256 * passes];
		histogram.Clear();

		int pairs = count & ~1;
		int i = 0;
		for (; i < pairs; i += 2)
		{
				uint freq0 = src[i].Frequency;
				uint freq1 = src[i + 1].Frequency;
				histogram[(int)(freq0 & 0xFF)]++;
				histogram[256 + ((int)(freq0 >> 8) & 0xFF)]++;
				histogram[(int)(freq1 & 0xFF)]++;
				histogram[256 + ((int)(freq1 >> 8) & 0xFF)]++;
		}

		if ((count & 1) != 0)
		{
				uint freq = src[i].Frequency;
				histogram[(int)(freq & 0xFF)]++;
				histogram[256 + ((int)(freq >> 8) & 0xFF)]++;
		}

		var current = src;
		var next = scratch;

			int totalPasses = histogram[256] == count ? 1 : passes;

			Span<int> offsets = stackalloc int[256];

			for (int pass = 0; pass < totalPasses; pass++)
			{
				int offset = pass << 8;
				offsets.Clear();
				int running = 0;
				for (int bucket = 0; bucket < 256; bucket++)
				{
				offsets[bucket] = running;
				running += histogram[offset + bucket];
			}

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
				int dst = offsets[bucket0];
				offsets[bucket0] = dst + 2;
				next[dst] = current[i];
				next[dst + 1] = current[i + 1];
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
				uint value = (uint)current[i].Frequency >> (pass << 3);
				int bucket = (int)(value & 0xFF);
				int dst = offsets[bucket]++;
				next[dst] = current[i];
			}

			var tmp = current;
			current = next;
			next = tmp;
		}

			return current.Slice(0, count);
	}

		private static void BuildPolarCodes(Span<PolarSymbol> sortedSymbols, Span<byte> codeSizes, out uint maxCodeSize)
		{
			int count = sortedSymbols.Length;
		Span<int> adjustedFreq = stackalloc int[MaxSupportedSymbols];
		adjustedFreq.Clear();

		uint originalTotal = 0;
		uint currentTotal = 0;
		for (int i = 0; i < count; i++)
		{
			uint freq = sortedSymbols[(int)(count - 1 - i)].Frequency;
			originalTotal += freq;
			uint length = LzhamMath.TotalBits(freq);
			uint adjusted = 1u << (int)(length - 1);
			adjustedFreq[i] = (int)adjusted;
			currentTotal += adjusted;
		}

		uint treeTotal = 1u << (int)(LzhamMath.TotalBits(originalTotal) - 1);
		if (treeTotal < originalTotal)
			treeTotal <<= 1;

		int startIndex = 0;
		while (currentTotal < treeTotal && startIndex < count)
		{
			for (int i = startIndex; i < count; i++)
			{
				int freq = adjustedFreq[i];
				if ((currentTotal + (uint)freq) <= treeTotal)
				{
					adjustedFreq[i] += freq;
					currentTotal += (uint)freq;
					if (currentTotal == treeTotal)
						break;
				}
				else
				{
					startIndex = i + 1;
				}
			}
		}

		uint treeBits = LzhamMath.TotalBits(treeTotal);
		maxCodeSize = 0;
		for (int i = 0; i < count; i++)
		{
			uint codeSize = treeBits - LzhamMath.TotalBits((uint)adjustedFreq[i]);
			maxCodeSize = Math.Max(maxCodeSize, codeSize);
			codeSizes[sortedSymbols[count - 1 - i].Symbol] = (byte)codeSize;
		}
	}
}
