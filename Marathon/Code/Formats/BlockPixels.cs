namespace Marathon.Formats;

/// <summary>Decodes one mip of a texture to floats (RGBA, sRGB formats made linear), for running the game's shaders on it.</summary>
public static class BlockPixels
{
	/// <param name="result">Where to put the numbers, exactly four a pixel.</param>
	/// <returns>The same array, or null for formats that aren't handled (BC6H).</returns>
	public static float[] Decode( ReadOnlySpan<byte> data, uint format, int width, int height, float[] result )
	{
		int blockBytes = format switch { >= 70 and <= 72 or >= 79 and <= 81 => 8, >= 73 and <= 78 or >= 82 and <= 84 or >= 97 and <= 99 => 16, _ => 0 };
		if ( blockBytes == 0 )
		{
			int channels = format switch { >= 27 and <= 32 or >= 87 and <= 93 => 4, >= 48 and <= 52 => 2, >= 60 and <= 65 => 1, _ => 0 };
			if ( channels == 0 || data.Length < width * height * channels ) return null;
			for ( int i = 0; i < width * height; i++ )
			{
				for ( int c = 0; c < 4; c++ ) result[i * 4 + c] = c < channels ? data[i * channels + c] / 255f : c == 3 ? 1 : 0;
				if ( format >= 87 && channels == 4 ) (result[i * 4], result[i * 4 + 2]) = (result[i * 4 + 2], result[i * 4]);
			}
		}
		else
		{
			Span<byte> pixels = stackalloc byte[64];
			int across = Math.Max( 1, (width + 3) / 4 ), down = Math.Max( 1, (height + 3) / 4 );
			if ( data.Length < across * down * blockBytes ) return null;
			for ( int by = 0; by < down; by++ )
				for ( int bx = 0; bx < across; bx++ )
				{
					var block = data.Slice( (by * across + bx) * blockBytes, blockBytes );
					switch ( format )
					{
						case <= 72: Bc1( block, pixels, true ); break;
						case <= 75: Bc1( block[8..], pixels, false ); for ( int i = 0; i < 16; i++ ) pixels[i * 4 + 3] = (byte)((block[i >> 1] >> (i & 1) * 4 & 15) * 17); break;
						case <= 78: Bc1( block[8..], pixels, false ); Bc4( block, pixels, 3 ); break;
						case <= 81: pixels.Clear(); Bc4( block, pixels, 0 ); for ( int i = 0; i < 16; i++ ) pixels[i * 4 + 3] = 255; break;
						case <= 84: pixels.Clear(); Bc4( block, pixels, 0 ); Bc4( block[8..], pixels, 1 ); for ( int i = 0; i < 16; i++ ) pixels[i * 4 + 3] = 255; break;
						default: Bc7( block, pixels ); break;
					}
					for ( int y = 0; y < 4 && by * 4 + y < height; y++ )
						for ( int x = 0; x < 4 && bx * 4 + x < width; x++ )
						{
							int to = ((by * 4 + y) * width + bx * 4 + x) * 4, from = (y * 4 + x) * 4;
							for ( int c = 0; c < 4; c++ ) result[to + c] = pixels[from + c] / 255f;
						}
				}
		}
		if ( format is 29 or 72 or 75 or 78 or 91 or 99 )
			for ( int i = 0; i < result.Length; i++ )
				if ( (i & 3) != 3 ) result[i] = ToLinear( result[i] );
		return result;
	}

	public static float ToLinear( float v ) => v <= 0.04045f ? v / 12.92f : MathF.Pow( (v + 0.055f) / 1.055f, 2.4f );
	public static float ToSrgb( float v ) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow( v, 1 / 2.4f ) - 0.055f;

	static void Bc1( ReadOnlySpan<byte> b, Span<byte> pixels, bool cutout )
	{
		int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8;
		Span<int> p = stackalloc int[16];
		static void Set( Span<int> p, int i, int c )
		{
			int r = c >> 11, g = c >> 5 & 63, bl = c & 31;
			p[i * 4] = r << 3 | r >> 2; p[i * 4 + 1] = g << 2 | g >> 4; p[i * 4 + 2] = bl << 3 | bl >> 2; p[i * 4 + 3] = 255;
		}
		Set( p, 0, c0 );
		Set( p, 1, c1 );
		bool four = c0 > c1 || !cutout;
		for ( int c = 0; c < 3; c++ )
		{
			p[8 + c] = four ? (2 * p[c] + p[4 + c]) / 3 : (p[c] + p[4 + c]) / 2;
			p[12 + c] = four ? (p[c] + 2 * p[4 + c]) / 3 : 0;
		}
		p[11] = 255;
		p[15] = four ? 255 : 0;
		uint bits = (uint)(b[4] | b[5] << 8 | b[6] << 16 | b[7] << 24);
		for ( int i = 0; i < 16; i++, bits >>= 2 )
			for ( int c = 0; c < 4; c++ ) pixels[i * 4 + c] = (byte)p[(int)(bits & 3) * 4 + c];
	}

	static void Bc4( ReadOnlySpan<byte> b, Span<byte> pixels, int channel )
	{
		Span<int> p = stackalloc int[8];
		p[0] = b[0]; p[1] = b[1];
		if ( p[0] > p[1] ) for ( int i = 1; i < 7; i++ ) p[i + 1] = ((7 - i) * p[0] + i * p[1]) / 7;
		else { for ( int i = 1; i < 5; i++ ) p[i + 1] = ((5 - i) * p[0] + i * p[1]) / 5; p[6] = 0; p[7] = 255; }
		ulong bits = 0;
		for ( int i = 0; i < 6; i++ ) bits |= (ulong)b[2 + i] << i * 8;
		for ( int i = 0; i < 16; i++, bits >>= 3 ) pixels[i * 4 + channel] = (byte)p[(int)(bits & 7)];
	}

	// Per mode: subsets, partition bits, rotation bits, index selection bits, colour bits, alpha bits, p-bits per endpoint, p-bits per subset, index bits, second index bits.
	static readonly byte[][] Modes =
	[
		[3, 4, 0, 0, 4, 0, 1, 0, 3, 0], [2, 6, 0, 0, 6, 0, 0, 1, 3, 0], [3, 6, 0, 0, 5, 0, 0, 0, 2, 0], [2, 6, 0, 0, 7, 0, 1, 0, 2, 0],
		[1, 0, 2, 1, 5, 6, 0, 0, 2, 3], [1, 0, 2, 0, 7, 8, 0, 0, 2, 2], [1, 0, 0, 0, 7, 7, 1, 0, 4, 0], [2, 6, 0, 0, 5, 5, 1, 0, 2, 0]
	];

	static readonly byte[][] Weights = [null, null, [0, 21, 43, 64], [0, 9, 18, 27, 37, 46, 55, 64], [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64]];

	// Two subsets: bit i is pixel i's subset.
	static readonly ushort[] Two =
	[
		0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
		0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
		0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
		0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22
	];

	// Three subsets: two bits a pixel, pixel 0 lowest.
	static readonly uint[] Three =
	[
		0xAA685050, 0x6A5A5040, 0x5A5A4200, 0x5450A0A8, 0xA5A50000, 0xA0A05050, 0x5555A0A0, 0x5A5A5050, 0xAA550000, 0xAA555500, 0xAAAA5500, 0x90909090, 0x94949494, 0xA4A4A4A4, 0xA9A59450, 0x2A0A4250,
		0xA5945040, 0x0A425054, 0xA5A5A500, 0x55A0A0A0, 0xA8A85454, 0x6A6A4040, 0xA4A45000, 0x1A1A0500, 0x0050A4A4, 0xAAA59090, 0x14696914, 0x69691400, 0xA08585A0, 0xAA821414, 0x50A4A450, 0x6A5A0200,
		0xA9A58000, 0x5090A0A8, 0xA8A09050, 0x24242424, 0x00AA5500, 0x24924924, 0x24499224, 0x50A50A50, 0x500AA550, 0xAAAA4444, 0x66660000, 0xA5A0A5A0, 0x50A050A0, 0x69286928, 0x44AAAA44, 0x66666600,
		0xAA444444, 0x54A854A8, 0x95809580, 0x96969600, 0xA85454A8, 0x80959580, 0xAA141414, 0x96960000, 0xAAAA1414, 0xA05050A0, 0xA0A5A5A0, 0x96000000, 0x40804080, 0xA9A8A9A8, 0xAAAAAA44, 0x2A4A5254
	];

	static readonly byte[] Anchor2 =
	[
		15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
		15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15
	];

	static readonly byte[] Anchor3A =
	[
		3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
		8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3
	];

	static readonly byte[] Anchor3B =
	[
		15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
		15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8
	];

	static void Bc7( ReadOnlySpan<byte> block, Span<byte> pixels )
	{
		pixels.Clear();
		if ( block[0] == 0 ) return;
		int mode = 0;
		while ( (block[0] >> mode & 1) == 0 ) mode++;
		var m = Modes[mode];
		int bit = mode + 1, subsets = m[0];
		int partition = Bits( block, ref bit, m[1] ), rotation = Bits( block, ref bit, m[2] ), swap = Bits( block, ref bit, m[3] );

		Span<int> e = stackalloc int[24]; // [endpoint * 4 + channel]
		int ends = subsets * 2;
		for ( int c = 0; c < 4; c++ )
			for ( int i = 0; i < ends; i++ ) e[i * 4 + c] = Bits( block, ref bit, c < 3 ? m[4] : m[5] );
		int colorBits = m[4], alphaBits = m[5];
		if ( m[6] + m[7] > 0 )
		{
			for ( int i = 0; i < ends; i++ )
			{
				if ( m[7] > 0 && (i & 1) == 1 ) continue;
				int p = Bits( block, ref bit, 1 );
				for ( int j = i; j < (m[7] > 0 ? i + 2 : i + 1); j++ )
					for ( int c = 0; c < 4; c++ ) e[j * 4 + c] = e[j * 4 + c] << 1 | p;
			}
			colorBits++;
			if ( alphaBits > 0 ) alphaBits++;
		}
		for ( int i = 0; i < ends; i++ )
			for ( int c = 0; c < 4; c++ )
			{
				int bits = c < 3 ? colorBits : alphaBits;
				if ( bits == 0 ) { e[i * 4 + c] = 255; continue; }
				int v = e[i * 4 + c] << 8 - bits;
				e[i * 4 + c] = v | v >> bits;
			}

		Span<int> first = stackalloc int[16];
		Span<int> second = stackalloc int[16];
		Span<int> subset = stackalloc int[16];
		for ( int i = 0; i < 16; i++ )
		{
			subset[i] = subsets == 1 ? 0 : subsets == 2 ? Two[partition] >> i & 1 : (int)(Three[partition] >> i * 2 & 3);
			bool anchor = i == 0 || subsets == 2 && i == Anchor2[partition] || subsets == 3 && (i == Anchor3A[partition] || i == Anchor3B[partition]);
			first[i] = Bits( block, ref bit, anchor ? m[8] - 1 : m[8] );
		}
		if ( m[9] > 0 ) for ( int i = 0; i < 16; i++ ) second[i] = Bits( block, ref bit, i == 0 ? m[9] - 1 : m[9] );

		for ( int i = 0; i < 16; i++ )
		{
			int colorWeight = Weights[m[8]][first[i]], alphaWeight = colorWeight;
			if ( m[9] > 0 )
			{
				alphaWeight = Weights[m[9]][second[i]];
				if ( swap == 1 ) (colorWeight, alphaWeight) = (alphaWeight, colorWeight);
			}
			int a = subset[i] * 8, b = a + 4;
			for ( int c = 0; c < 4; c++ )
			{
				int w = c < 3 ? colorWeight : alphaWeight;
				pixels[i * 4 + c] = (byte)((64 - w) * e[a + c] + w * e[b + c] + 32 >> 6);
			}
			if ( rotation > 0 ) (pixels[i * 4 + 3], pixels[i * 4 + rotation - 1]) = (pixels[i * 4 + rotation - 1], pixels[i * 4 + 3]);
		}
	}

	static int Bits( ReadOnlySpan<byte> block, ref int bit, int count )
	{
		int value = 0;
		for ( int i = 0; i < count; i++, bit++ ) value |= (block[bit >> 3] >> (bit & 7) & 1) << i;
		return value;
	}
}
