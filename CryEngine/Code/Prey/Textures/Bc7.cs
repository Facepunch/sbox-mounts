using System;

namespace Prey.Textures;

/// <summary>
/// BC7: a full block decoder (all eight modes), and a mode 6 encoder for the textures the mount generates.
/// Mode 6 is one RGBA endpoint pair at 7 bits plus a p-bit, with 4-bit indices: simple and good for smooth data.
/// </summary>
internal static class Bc7
{
	// Per mode: subsets, partition bits, rotation bits, index selection bits, colour bits, alpha bits,
	// endpoint p-bits, shared p-bits, index bits, secondary index bits
	static readonly int[,] Modes =
	{
		{ 3, 4, 0, 0, 4, 0, 1, 0, 3, 0 },
		{ 2, 6, 0, 0, 6, 0, 0, 1, 3, 0 },
		{ 3, 6, 0, 0, 5, 0, 0, 0, 2, 0 },
		{ 2, 6, 0, 0, 7, 0, 1, 0, 2, 0 },
		{ 1, 0, 2, 1, 5, 6, 0, 0, 2, 3 },
		{ 1, 0, 2, 0, 7, 8, 0, 0, 2, 2 },
		{ 1, 0, 0, 0, 7, 7, 1, 0, 4, 0 },
		{ 2, 6, 0, 0, 5, 5, 1, 0, 2, 0 },
	};

	static readonly byte[] Weights2 = { 0, 21, 43, 64 };
	static readonly byte[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
	static readonly byte[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

	// Two-subset partitions as masks: bit i set means pixel i is in subset 1
	static readonly ushort[] Partition2 =
	{
		0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
		0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
		0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
		0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22,
	};

	static readonly string[] Partition3 =
	{
		"0011001102212222", "0001001122112221", "0000200122112211", "0222002200110111",
		"0000000011221122", "0011001100220022", "0022002211111111", "0011001122112211",
		"0000000011112222", "0000111111112222", "0000111122222222", "0012001200120012",
		"0112011201120112", "0122012201220122", "0011011211221222", "0011200122002220",
		"0001001101121122", "0111001120012200", "0000112211221122", "0022002200221111",
		"0111011102220222", "0001000122212221", "0000001101220122", "0000110022102210",
		"0122012200110000", "0012001211222222", "0110122112210110", "0000011012211221",
		"0022110211020022", "0110011020022222", "0011012201220011", "0000200022112221",
		"0000000211221222", "0222002200120011", "0011001200220222", "0120012001200120",
		"0000111122220000", "0120120120120120", "0120201212010120", "0011220011220011",
		"0011112222000011", "0101010122222222", "0000000021212121", "0022112200221122",
		"0022001100220011", "0220122102201221", "0101222222220101", "0000212121212121",
		"0101010101012222", "0222011102220111", "0002111200021112", "0000211221122112",
		"0222011101110222", "0002111211120002", "0110011001102222", "0000000021122112",
		"0110011022222222", "0022001100110022", "0022112211220022", "0000000000002112",
		"0002000100020001", "0222122202221222", "0101222222222222", "0111201122012220",
	};

	static readonly byte[] Anchor2 =
	{
		15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
		15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
		15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
		6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
	};

	static readonly byte[] Anchor3a =
	{
		3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
		3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
		8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
		3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
	};

	static readonly byte[] Anchor3b =
	{
		15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
		15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
		15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
		15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
	};

	ref struct Bits
	{
		readonly ReadOnlySpan<byte> data;
		int position;

		public Bits( ReadOnlySpan<byte> data ) { this.data = data; position = 0; }

		public int Read( int count )
		{
			int value = 0;
			for ( int i = 0; i < count; i++, position++ )
				value |= ((data[position >> 3] >> (position & 7)) & 1) << i;
			return value;
		}
	}

	public static void DecodeBlock( ReadOnlySpan<byte> block, Span<byte> pixels )
	{
		int mode = 0;
		while ( mode < 8 && (block[0] & (1 << mode)) == 0 )
			mode++;

		if ( mode == 8 )
		{
			pixels.Clear();
			return;
		}

		var bits = new Bits( block );
		bits.Read( mode + 1 );

		int subsets = Modes[mode, 0];
		int partition = bits.Read( Modes[mode, 1] );
		int rotation = bits.Read( Modes[mode, 2] );
		int indexSelection = bits.Read( Modes[mode, 3] );
		int colorBits = Modes[mode, 4];
		int alphaBits = Modes[mode, 5];
		int endpointPBits = Modes[mode, 6];
		int sharedPBits = Modes[mode, 7];
		int indexBits = Modes[mode, 8];
		int indexBits2 = Modes[mode, 9];

		// Endpoints: [subset * 2 + end, channel]
		Span<int> endpoints = stackalloc int[6 * 4];
		for ( int c = 0; c < 3; c++ )
			for ( int e = 0; e < subsets * 2; e++ )
				endpoints[e * 4 + c] = bits.Read( colorBits );

		for ( int e = 0; e < subsets * 2; e++ )
			endpoints[e * 4 + 3] = alphaBits > 0 ? bits.Read( alphaBits ) : 255;

		int cb = colorBits, ab = alphaBits;
		if ( endpointPBits != 0 || sharedPBits != 0 )
		{
			Span<int> pbits = stackalloc int[6];
			if ( endpointPBits != 0 )
				for ( int e = 0; e < subsets * 2; e++ ) pbits[e] = bits.Read( 1 );
			else
				for ( int s = 0; s < subsets; s++ ) pbits[s * 2] = pbits[s * 2 + 1] = bits.Read( 1 );

			for ( int e = 0; e < subsets * 2; e++ )
			{
				for ( int c = 0; c < 3; c++ ) endpoints[e * 4 + c] = (endpoints[e * 4 + c] << 1) | pbits[e];
				if ( alphaBits > 0 ) endpoints[e * 4 + 3] = (endpoints[e * 4 + 3] << 1) | pbits[e];
			}
			cb++;
			if ( alphaBits > 0 ) ab++;
		}

		for ( int e = 0; e < subsets * 2; e++ )
		{
			for ( int c = 0; c < 3; c++ ) endpoints[e * 4 + c] = Expand( endpoints[e * 4 + c], cb );
			if ( alphaBits > 0 ) endpoints[e * 4 + 3] = Expand( endpoints[e * 4 + 3], ab );
		}

		Span<int> subsetOf = stackalloc int[16];
		for ( int i = 0; i < 16; i++ )
		{
			subsetOf[i] = subsets switch
			{
				2 => (Partition2[partition] >> i) & 1,
				3 => Partition3[partition][i] - '0',
				_ => 0,
			};
		}

		Span<int> index = stackalloc int[16];
		Span<int> index2 = stackalloc int[16];
		for ( int i = 0; i < 16; i++ )
		{
			int n = IsAnchor( i, subsets, partition ) ? indexBits - 1 : indexBits;
			index[i] = bits.Read( n );
		}
		if ( indexBits2 > 0 )
		{
			for ( int i = 0; i < 16; i++ )
				index2[i] = bits.Read( i == 0 ? indexBits2 - 1 : indexBits2 );
		}

		for ( int i = 0; i < 16; i++ )
		{
			int s = subsetOf[i];
			int colorIndex = index[i], alphaIndex = index[i];
			int colorPrecision = indexBits, alphaPrecision = indexBits;

			if ( indexBits2 > 0 )
			{
				if ( indexSelection == 0 )
				{
					alphaIndex = index2[i];
					alphaPrecision = indexBits2;
				}
				else
				{
					colorIndex = index2[i];
					colorPrecision = indexBits2;
				}
			}

			int cw = Weight( colorPrecision, colorIndex );
			int aw = Weight( alphaPrecision, alphaIndex );

			int e0 = s * 2 * 4, e1 = (s * 2 + 1) * 4;
			int r = Lerp( endpoints[e0], endpoints[e1], cw );
			int g = Lerp( endpoints[e0 + 1], endpoints[e1 + 1], cw );
			int b = Lerp( endpoints[e0 + 2], endpoints[e1 + 2], cw );
			int a = alphaBits > 0 ? Lerp( endpoints[e0 + 3], endpoints[e1 + 3], aw ) : 255;

			switch ( rotation )
			{
				case 1: (r, a) = (a, r); break;
				case 2: (g, a) = (a, g); break;
				case 3: (b, a) = (a, b); break;
			}

			pixels[i * 4] = (byte)r;
			pixels[i * 4 + 1] = (byte)g;
			pixels[i * 4 + 2] = (byte)b;
			pixels[i * 4 + 3] = (byte)a;
		}
	}

	static bool IsAnchor( int i, int subsets, int partition )
	{
		if ( i == 0 ) return true;
		if ( subsets == 2 ) return i == Anchor2[partition];
		if ( subsets == 3 ) return i == Anchor3a[partition] || i == Anchor3b[partition];
		return false;
	}

	static int Expand( int value, int bits ) => (value << (8 - bits)) | (value >> (2 * bits - 8));

	static int Weight( int precision, int index ) => precision switch
	{
		2 => Weights2[index],
		3 => Weights3[index],
		_ => Weights4[index],
	};

	static int Lerp( int a, int b, int w ) => ((64 - w) * a + w * b + 32) >> 6;

	/// <summary>
	/// Encode a 4x4 RGBA8 block (64 bytes) as BC7 mode 6: endpoints from the block's extent along its
	/// principal axis, 7-bit endpoints plus a p-bit each, and the nearest of 16 interpolated colours per pixel.
	/// </summary>
	public static void EncodeMode6( ReadOnlySpan<byte> pixels, Span<byte> block )
	{
		// Mean and principal axis (power iteration on the covariance)
		Span<float> mean = stackalloc float[4];
		for ( int i = 0; i < 16; i++ )
			for ( int c = 0; c < 4; c++ ) mean[c] += pixels[i * 4 + c];
		for ( int c = 0; c < 4; c++ ) mean[c] /= 16f;

		Span<float> cov = stackalloc float[16];
		for ( int i = 0; i < 16; i++ )
		{
			for ( int a = 0; a < 4; a++ )
			{
				float da = pixels[i * 4 + a] - mean[a];
				for ( int b = a; b < 4; b++ )
					cov[a * 4 + b] += da * (pixels[i * 4 + b] - mean[b]);
			}
		}
		for ( int a = 0; a < 4; a++ )
			for ( int b = 0; b < a; b++ ) cov[a * 4 + b] = cov[b * 4 + a];

		Span<float> axis = stackalloc float[4] { 1, 1, 1, 1 };
		Span<float> next = stackalloc float[4];
		for ( int iter = 0; iter < 6; iter++ )
		{
			float len = 0;
			for ( int a = 0; a < 4; a++ )
			{
				float sum = 0;
				for ( int b = 0; b < 4; b++ ) sum += cov[a * 4 + b] * axis[b];
				next[a] = sum;
				len += sum * sum;
			}
			if ( len < 1e-6f ) break;
			len = 1f / MathF.Sqrt( len );
			for ( int a = 0; a < 4; a++ ) axis[a] = next[a] * len;
		}

		float min = float.MaxValue, max = float.MinValue;
		for ( int i = 0; i < 16; i++ )
		{
			float t = 0;
			for ( int c = 0; c < 4; c++ ) t += (pixels[i * 4 + c] - mean[c]) * axis[c];
			min = Math.Min( min, t );
			max = Math.Max( max, t );
		}

		// Endpoints as 8-bit values, then quantised to 7 bits + p-bit (the p-bit picked per endpoint for least error)
		Span<int> e0 = stackalloc int[4];
		Span<int> e1 = stackalloc int[4];
		for ( int c = 0; c < 4; c++ )
		{
			e0[c] = Math.Clamp( (int)MathF.Round( mean[c] + axis[c] * min ), 0, 255 );
			e1[c] = Math.Clamp( (int)MathF.Round( mean[c] + axis[c] * max ), 0, 255 );
		}

		Span<int> q0 = stackalloc int[4];
		Span<int> q1 = stackalloc int[4];
		Span<int> d0 = stackalloc int[4];
		Span<int> d1 = stackalloc int[4];
		Span<int> palette = stackalloc int[64];
		Span<int> indices = stackalloc int[16];
		Span<float> ap = stackalloc float[4];
		Span<float> bp = stackalloc float[4];
		int p0 = 0, p1 = 0;

		// Pick indices for the current endpoints, then refit the endpoints to those indices by least squares
		for ( int pass = 0; pass < 3; pass++ )
		{
			p0 = BestPBit( e0 );
			p1 = BestPBit( e1 );
			for ( int c = 0; c < 4; c++ )
			{
				q0[c] = Quantize( e0[c], p0 );
				q1[c] = Quantize( e1[c], p1 );
				d0[c] = (q0[c] << 1) | p0;
				d1[c] = (q1[c] << 1) | p1;
			}

			for ( int k = 0; k < 16; k++ )
				for ( int c = 0; c < 4; c++ ) palette[k * 4 + c] = Lerp( d0[c], d1[c], Weights4[k] );

			// Project onto the endpoint line for a first guess, then check its neighbours
			int dx = d1[0] - d0[0], dy = d1[1] - d0[1], dz = d1[2] - d0[2], dw = d1[3] - d0[3];
			int len2 = dx * dx + dy * dy + dz * dz + dw * dw;

			for ( int i = 0; i < 16; i++ )
			{
				int guess = 0;
				if ( len2 > 0 )
				{
					int dot = (pixels[i * 4] - d0[0]) * dx + (pixels[i * 4 + 1] - d0[1]) * dy + (pixels[i * 4 + 2] - d0[2]) * dz + (pixels[i * 4 + 3] - d0[3]) * dw;
					guess = Math.Clamp( (int)MathF.Round( dot * 15f / len2 ), 0, 15 );
				}

				int best = guess, bestError = int.MaxValue;
				for ( int k = Math.Max( 0, guess - 1 ); k <= Math.Min( 15, guess + 1 ); k++ )
				{
					int err = 0;
					for ( int c = 0; c < 4; c++ )
					{
						int d = pixels[i * 4 + c] - palette[k * 4 + c];
						err += d * d;
					}
					if ( err < bestError ) { bestError = err; best = k; }
				}
				indices[i] = best;
			}

			if ( pass == 2 )
				break;

			// Minimise sum |(1-w) e0 + w e1 - p|^2 over e0, e1 (same normal equations for every channel)
			float aa = 0, ab = 0, bb = 0;
			ap.Clear();
			bp.Clear();
			for ( int i = 0; i < 16; i++ )
			{
				float w = Weights4[indices[i]] / 64f, iw = 1f - w;
				aa += iw * iw; ab += iw * w; bb += w * w;
				for ( int c = 0; c < 4; c++ )
				{
					ap[c] += iw * pixels[i * 4 + c];
					bp[c] += w * pixels[i * 4 + c];
				}
			}

			float det = aa * bb - ab * ab;
			if ( MathF.Abs( det ) < 1e-6f )
				break;

			for ( int c = 0; c < 4; c++ )
			{
				e0[c] = Math.Clamp( (int)MathF.Round( (bb * ap[c] - ab * bp[c]) / det ), 0, 255 );
				e1[c] = Math.Clamp( (int)MathF.Round( (aa * bp[c] - ab * ap[c]) / det ), 0, 255 );
			}
		}

		// The anchor (pixel 0) must have its top index bit clear: swap endpoints and invert indices if not
		if ( indices[0] >= 8 )
		{
			for ( int c = 0; c < 4; c++ ) (q0[c], q1[c]) = (q1[c], q0[c]);
			(p0, p1) = (p1, p0);
			for ( int i = 0; i < 16; i++ ) indices[i] = 15 - indices[i];
		}

		// Pack: mode bit, R0 R1 G0 G1 B0 B1 A0 A1 (7 bits), p0 p1, indices (pixel 0 has 3 bits)
		block.Clear();
		int pos = 0;
		void Put( Span<byte> b, int value, int count )
		{
			for ( int i = 0; i < count; i++, pos++ )
				if ( ((value >> i) & 1) != 0 ) b[pos >> 3] |= (byte)(1 << (pos & 7));
		}

		Put( block, 1 << 6, 7 );
		for ( int c = 0; c < 4; c++ )
		{
			Put( block, q0[c], 7 );
			Put( block, q1[c], 7 );
		}
		Put( block, p0, 1 );
		Put( block, p1, 1 );
		for ( int i = 0; i < 16; i++ )
			Put( block, indices[i], i == 0 ? 3 : 4 );
	}

	static int Quantize( int value, int pbit ) => Math.Clamp( (value - pbit + 1) >> 1, 0, 127 );

	static int BestPBit( ReadOnlySpan<int> endpoint )
	{
		int error0 = 0, error1 = 0;
		for ( int c = 0; c < 4; c++ )
		{
			int v0 = (Quantize( endpoint[c], 0 ) << 1) - endpoint[c];
			int v1 = ((Quantize( endpoint[c], 1 ) << 1) | 1) - endpoint[c];
			error0 += v0 * v0;
			error1 += v1 * v1;
		}
		return error1 < error0 ? 1 : 0;
	}
}
