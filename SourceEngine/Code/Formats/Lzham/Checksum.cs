// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal static class LzhamChecksum
{
	private const uint AdlerBase = 65521;

	public static uint Adler32(ReadOnlySpan<byte> data, uint initial = 1)
	{
		uint s1 = initial & 0xFFFF;
		uint s2 = (initial >> 16) & 0xFFFF;

		int index = 0;
		int length = data.Length;

		while (length > 0)
		{
			int block = Math.Min(length, 5552);
			length -= block;

			for (int i = 0; i < block; i++)
			{
				s1 = (s1 + data[index++]) % AdlerBase;
				s2 = (s2 + s1) % AdlerBase;
			}
		}

		return (s2 << 16) | s1;
	}
}
