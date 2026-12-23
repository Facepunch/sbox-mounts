namespace Marathon.Formats;

/// <summary>
/// The rough average colour of BC7 blocks, from their endpoints alone. Enough to tell a normal
/// map from a mask without decoding pixels or asking the graphics card for them.
/// </summary>
public static class Bc7Average
{
	// Per mode: subsets, partition bits, rotation bits, index selection bits, colour bits, alpha bits, p-bits per endpoint, p-bits per subset.
	static readonly byte[][] Modes =
	[
		[3, 4, 0, 0, 4, 0, 1, 0], [2, 6, 0, 0, 6, 0, 0, 1], [3, 6, 0, 0, 5, 0, 0, 0], [2, 6, 0, 0, 7, 0, 1, 0],
		[1, 0, 2, 1, 5, 6, 0, 0], [1, 0, 2, 0, 7, 8, 0, 0], [1, 0, 0, 0, 7, 7, 1, 0], [2, 6, 0, 0, 5, 5, 1, 0]
	];

	public static (float R, float G, float B, float A) Of( ReadOnlySpan<byte> blocks )
	{
		Span<float> total = stackalloc float[4];
		Span<float> color = stackalloc float[4];
		int count = 0;
		for ( int o = 0; o + 16 <= blocks.Length; o += 16 )
		{
			var block = blocks.Slice( o, 16 );
			if ( block[0] == 0 ) continue; // reserved mode: transparent black
			int mode = 0;
			while ( (block[0] >> mode & 1) == 0 ) mode++;
			var m = Modes[mode];
			int bit = mode + 1 + m[1];
			int rotation = Bits( block, ref bit, m[2] );
			bit += m[3];

			int endpoints = m[0] * 2;
			color.Clear();
			for ( int c = 0; c < 4; c++ )
			{
				int bits = c < 3 ? m[4] : m[5];
				if ( bits == 0 ) { color[c] = 1; continue; }
				for ( int e = 0; e < endpoints; e++ ) color[c] += Bits( block, ref bit, bits ) / (float)((1 << bits) - 1);
				color[c] /= endpoints;
			}
			if ( rotation > 0 ) (color[3], color[rotation - 1]) = (color[rotation - 1], color[3]);
			for ( int c = 0; c < 4; c++ ) total[c] += color[c];
			count++;
		}
		if ( count == 0 ) return (0, 0, 0, 0);
		return (total[0] / count, total[1] / count, total[2] / count, total[3] / count);
	}

	static int Bits( ReadOnlySpan<byte> block, ref int bit, int count )
	{
		int value = 0;
		for ( int i = 0; i < count; i++, bit++ ) value |= (block[bit >> 3] >> (bit & 7) & 1) << i;
		return value;
	}
}
