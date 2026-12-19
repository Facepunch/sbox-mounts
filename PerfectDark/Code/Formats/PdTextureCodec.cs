using System;
using System.IO;

namespace PerfectDark.Formats;

/// <summary>
/// Decodes one texture's data.
///
/// The first byte says whether the texture is the "zlib" kind (paletted, indices deflated) or the other
/// kind, where each image names one of ten packing methods. Both kinds can hold several levels of
/// detail; only the first and largest is decoded here.
///
/// Textures stored inside model files keep the console's texture-memory layout (rows padded,
/// words swapped on odd rows); <see cref="DecodeN64"/> undoes it. The result is always plain RGBA.
///
/// Format reference: src/game/texdecompress.c in fgsfdsfgs/perfect_dark.
/// </summary>
public static class PdTextureCodec
{
	// Per format, indexed by PdTexFormat.
	static readonly int[] ChannelCount = { 4, 3, 3, 3, 2, 2, 1, 1, 1, 1, 1, 1, 1 };
	static readonly int[] ChannelSize = { 256, 32, 256, 32, 256, 16, 8, 256, 16, 256, 16, 256, 16 };
	static readonly int[] BitsPerPixel = { 32, 16, 24, 15, 16, 8, 4, 8, 4, 16, 16, 16, 16 };
	static readonly bool[] OneBitAlpha = { false, true, false, false, false, false, true, false, false, false, false, false, false };

	const int MaxPixels = 0x2000;

	public static PdImage DecodeBlob( byte[] d, int offset, int length )
	{
		if ( length <= 0 ) return null;

		try
		{
			bool zlib = (d[offset] & 0x40) != 0;
			var bits = new BitReader( d, offset + 1, length - 1 );
			return zlib ? DecodeZlib( d, offset + length, bits ) : DecodePacked( bits );
		}
		catch ( EndOfStreamException )
		{
			throw new InvalidDataException( "texture data ended early" );
		}
	}

	static PdTexFormat ReadFormat( int value )
	{
		if ( value < 0 || value > (int)PdTexFormat.Ci4Ia16 ) throw new InvalidDataException( $"unknown pixel format {value}" );
		return (PdTexFormat)value;
	}

	static bool IsPaletted( PdTexFormat f ) => f >= PdTexFormat.Ci8Rgba16;

	// ---- The zlib kind --------------------------------------------------------------------------

	static PdImage DecodeZlib( byte[] d, int end, BitReader bits )
	{
		var format = ReadFormat( bits.Read( 8 ) );
		if ( !IsPaletted( format ) ) throw new InvalidDataException( $"zlib texture with unpaletted format {format}" );

		int colours = bits.Read( 8 ) + 1;
		var palette = new int[colours];
		for ( int i = 0; i < colours; i++ ) palette[i] = bits.Read( 16 );

		int width = bits.Read( 8 );
		int height = bits.Read( 8 );
		if ( width == 0 || height == 0 ) return null;

		int at = bits.BytePosition;
		if ( !Rzip.Is1173( d, at ) || at + Rzip.HeaderSize > end ) throw new InvalidDataException( "zlib texture has no compressed block" );
		var packed = Rzip.Inflate( d, at, out _ );

		bool nibbles = format is PdTexFormat.Ci4Rgba16 or PdTexFormat.Ci4Ia16;
		int rowBytes = nibbles ? (width + 1) / 2 : width;
		if ( packed.Length < rowBytes * height ) throw new InvalidDataException( "zlib texture has too few indices" );

		bool ia = format is PdTexFormat.Ci8Ia16 or PdTexFormat.Ci4Ia16;
		var image = NewImage( width, height, format );

		for ( int y = 0; y < height; y++ )
		{
			for ( int x = 0; x < width; x++ )
			{
				int index = nibbles
					? packed[y * rowBytes + x / 2] >> ((x & 1) == 0 ? 4 : 0) & 0xF
					: packed[y * rowBytes + x];

				int colour = index < colours ? palette[index] : 0;
				Store( image, y * width + x, ia ? PdTexFormat.Ia16 : PdTexFormat.Rgba16, (uint)colour );
			}
		}

		return image;
	}

	// ---- The other kind -------------------------------------------------------------------------

	static PdImage DecodePacked( BitReader bits )
	{
		var format = ReadFormat( bits.Read( 4 ) );
		int width = bits.Read( 8 );
		int height = bits.Read( 8 );
		int method = bits.Read( 4 );

		if ( method > 9 ) throw new InvalidDataException( $"unknown packing method {method}" );
		if ( width == 0 || height == 0 ) return null;
		if ( width * height > MaxPixels ) throw new InvalidDataException( $"image too large ({width}x{height})" );
		if ( IsPaletted( format ) ) throw new InvalidDataException( $"packed texture with paletted format {format}" );

		int f = (int)format;
		int pixels = width * height;
		int channels = ChannelCount[f];
		var native = new uint[pixels];

		switch ( method )
		{
			case 0:
			case 1:
				ReadRaw( bits, format, width, height, native );
				break;

			case 2: // one Huffman table for every channel
			case 3: // a Huffman table for each channel
			case 4: // run-length
			case 8: // Huffman, then undo a predictor
			case 9: // run-length, then undo a predictor
			{
				int predictor = method >= 8 ? bits.Read( 3 ) : -1;

				// Planes one after another: all of the first channel, then all of the second...
				// The 1-bit alpha plane, when there is one, always sits where a fourth plane would.
				var planes = new int[pixels * 4];

				if ( method == 3 )
				{
					for ( int c = 0; c < channels; c++ ) Huffman( bits, planes, pixels * c, pixels, ChannelSize[f] );
				}
				else if ( method == 2 || method == 8 )
				{
					Huffman( bits, planes, 0, pixels * channels, ChannelSize[f] );
				}
				else
				{
					RunLength( bits, planes, pixels * channels );
				}

				if ( predictor >= 0 ) Unpredict( planes, width, channels * height, predictor, ChannelSize[f] );

				if ( OneBitAlpha[f] )
					for ( int i = 0; i < pixels; i++ ) planes[pixels * 3 + i] = bits.Read( 1 );

				for ( int i = 0; i < pixels; i++ ) native[i] = FromPlanes( format, planes, i, pixels );
				break;
			}

			case 5: // a table of colours, then an index a pixel in as few bits as will do
			case 6: // the same, indices Huffman coded
			case 7: // the same, indices run-length coded
			{
				int colours = bits.Read( 11 );
				var table = new uint[Math.Max( colours, 1 )];
				int bpp = BitsPerPixel[f];
				for ( int i = 0; i < colours; i++ )
					table[i] = bpp > 24 ? (uint)bits.Read( 24 ) << (bpp - 24) | (uint)bits.Read( bpp - 24 ) : (uint)bits.Read( bpp );

				var indices = new int[pixels];
				if ( method == 5 )
				{
					int size = BitSize( colours );
					for ( int i = 0; i < pixels; i++ ) indices[i] = bits.Read( size );
				}
				else if ( method == 6 ) Huffman( bits, indices, 0, pixels, colours );
				else RunLength( bits, indices, pixels );

				for ( int i = 0; i < pixels; i++ )
				{
					uint entry = (uint)indices[i] < (uint)colours ? table[indices[i]] : 0;
					native[i] = format switch
					{
						PdTexFormat.Rgb24 => entry << 8 | 0xFF,
						PdTexFormat.Rgb15 => entry << 1 | 1,
						_ => entry,
					};
				}
				break;
			}
		}

		var image = NewImage( width, height, format );
		for ( int i = 0; i < pixels; i++ ) Store( image, i, format, native[i] );
		return image;
	}

	static int BitSize( int count )
	{
		int bits = 0;
		for ( int v = count - 1; v > 0; v >>= 1 ) bits++;
		return bits;
	}

	/// <summary>
	/// Decode a texture stored the console's own way, uncompressed, as some models carry them.
	/// Returns null for a format/size pair this does not cover (the paletted ones).
	/// </summary>
	public static PdImage DecodeN64( byte[] d, int offset, int width, int height, int format, int size )
	{
		PdTexFormat? f = (format, size) switch
		{
			(0, 2) => PdTexFormat.Rgba16,
			(0, 3) => PdTexFormat.Rgba32,
			(3, 0) => PdTexFormat.Ia4,
			(3, 1) => PdTexFormat.Ia8,
			(3, 2) => PdTexFormat.Ia16,
			(4, 0) => PdTexFormat.I4,
			(4, 1) => PdTexFormat.I8,
			_ => null,
		};
		if ( f is null || width <= 0 || height <= 0 ) return null;

		// As the console's texture memory keeps them: each row padded to a whole number of 64-bit
		// lines (4 pixels at 16 or 32 bits, 8 at 8, 16 at 4), and in every second row the 32-bit
		// words swapped in pairs (for 32-bit pixels, the two 64-bit halves of each 128 bits).
		// Reference: texSwizzleInternal in src/game/texdecompress.c, called for embedded textures
		// by port/src/preprocess/filemodel.c, fgsfdsfgs/perfect_dark.
		int bitsPerPixel = f.Value switch { PdTexFormat.Rgba32 => 32, PdTexFormat.Rgba16 or PdTexFormat.Ia16 => 16, PdTexFormat.Ia8 or PdTexFormat.I8 => 8, _ => 4 };
		int padTo = bitsPerPixel switch { 32 or 16 => 4, 8 => 8, _ => 16 };
		int rowBytes = (width + padTo - 1) / padTo * padTo * bitsPerPixel / 8;
		if ( offset < 0 || (long)offset + (long)rowBytes * height > d.Length ) throw new InvalidDataException( "texture data runs past the end of the file" );

		var rows = new byte[rowBytes * height];
		Array.Copy( d, offset, rows, 0, rows.Length );
		int group = bitsPerPixel == 32 ? 8 : 4;
		for ( int y = 1; y < height; y += 2 )
		{
			int start = y * rowBytes;
			for ( int x = 0; x + group * 2 <= rowBytes; x += group * 2 )
			{
				for ( int k = 0; k < group; k++ )
					(rows[start + x + k], rows[start + x + group + k]) = (rows[start + x + group + k], rows[start + x + k]);
			}
		}

		var native = new uint[width * height];
		var line = new uint[width];
		try
		{
			for ( int y = 0; y < height; y++ )
			{
				ReadRaw( new BitReader( rows, y * rowBytes ), f.Value, width, 1, line );
				Array.Copy( line, 0, native, y * width, width );
			}
		}
		catch ( EndOfStreamException )
		{
			throw new InvalidDataException( "texture data runs past the end of the file" );
		}

		var image = NewImage( width, height, f.Value );
		for ( int i = 0; i < native.Length; i++ ) Store( image, i, f.Value, native[i] );
		return image;
	}

	static void ReadRaw( BitReader bits, PdTexFormat format, int width, int height, uint[] native )
	{
		for ( int y = 0; y < height; y++ )
		{
			for ( int x = 0; x < width; x++ )
			{
				int i = y * width + x;
				switch ( format )
				{
					case PdTexFormat.Rgba32: native[i] = (uint)bits.Read( 16 ) << 16 | (uint)bits.Read( 16 ); break;
					case PdTexFormat.Rgb24: native[i] = (uint)bits.Read( 24 ) << 8 | 0xFF; break;
					case PdTexFormat.Rgba16:
					case PdTexFormat.Ia16: native[i] = (uint)bits.Read( 16 ); break;
					case PdTexFormat.Rgb15: native[i] = (uint)bits.Read( 15 ) << 1 | 1; break;
					case PdTexFormat.Ia8:
					case PdTexFormat.I8: native[i] = (uint)bits.Read( 8 ); break;
					default: native[i] = (uint)bits.Read( 4 ); break;
				}
			}

			// Four-bit rows are stored in whole bytes.
			if ( format is PdTexFormat.Ia4 or PdTexFormat.I4 && (width & 1) != 0 ) bits.Read( 4 );
		}
	}

	/// <summary>Build a pixel's stored value from its separate channel values.</summary>
	static uint FromPlanes( PdTexFormat format, int[] p, int i, int n )
	{
		switch ( format )
		{
			case PdTexFormat.Rgba32: return (uint)p[i] << 24 | (uint)p[i + n] << 16 | (uint)p[i + n * 2] << 8 | (uint)p[i + n * 3];
			case PdTexFormat.Rgb24: return (uint)p[i] << 24 | (uint)p[i + n] << 16 | (uint)p[i + n * 2] << 8 | 0xFF;
			case PdTexFormat.Rgba16: return (uint)(p[i] << 11 | p[i + n] << 6 | p[i + n * 2] << 1 | p[i + n * 3]);
			case PdTexFormat.Rgb15: return (uint)(p[i] << 11 | p[i + n] << 6 | p[i + n * 2] << 1 | 1);
			case PdTexFormat.Ia16: return (uint)(p[i] << 8 | p[i + n]);
			case PdTexFormat.Ia8: return (uint)(p[i] << 4 | p[i + n]);
			case PdTexFormat.Ia4: return (uint)(p[i] << 1 | p[i + n * 3]);
			default: return (uint)p[i];
		}
	}

	static PdImage NewImage( int width, int height, PdTexFormat format ) =>
		new() { Width = width, Height = height, Format = format, Rgba = new byte[width * height * 4] };

	static byte Five( uint v ) => (byte)(v << 3 | v >> 2);

	/// <summary>Write one pixel, given its value in the stored format, as RGBA.</summary>
	static void Store( PdImage image, int index, PdTexFormat format, uint v )
	{
		byte r, g, b, a;
		switch ( format )
		{
			case PdTexFormat.Rgba32:
				r = (byte)(v >> 24); g = (byte)(v >> 16); b = (byte)(v >> 8); a = (byte)v;
				break;
			case PdTexFormat.Rgb24:
				r = (byte)(v >> 24); g = (byte)(v >> 16); b = (byte)(v >> 8); a = 255;
				break;
			case PdTexFormat.Rgba16:
				r = Five( v >> 11 & 31 ); g = Five( v >> 6 & 31 ); b = Five( v >> 1 & 31 ); a = (v & 1) != 0 ? (byte)255 : (byte)0;
				break;
			case PdTexFormat.Rgb15:
				r = Five( v >> 11 & 31 ); g = Five( v >> 6 & 31 ); b = Five( v >> 1 & 31 ); a = 255;
				break;
			case PdTexFormat.Ia16:
				r = g = b = (byte)(v >> 8); a = (byte)v;
				break;
			case PdTexFormat.Ia8:
				r = g = b = (byte)((v >> 4 & 15) * 17); a = (byte)((v & 15) * 17);
				break;
			case PdTexFormat.Ia4:
			{
				uint i = v >> 1 & 7;
				r = g = b = (byte)(i << 5 | i << 2 | i >> 1); a = (v & 1) != 0 ? (byte)255 : (byte)0;
				break;
			}
			// Intensity textures are their own alpha, as on the console (and fast3d/gfx_pc.cpp in the PC port).
			case PdTexFormat.I8:
				r = g = b = a = (byte)v;
				break;
			default:
				r = g = b = a = (byte)((v & 15) * 17);
				break;
		}

		int o = index * 4;
		image.Rgba[o] = r;
		image.Rgba[o + 1] = g;
		image.Rgba[o + 2] = b;
		image.Rgba[o + 3] = a;
		if ( a != 255 ) image.HasAlpha = true;
	}

	// ---- Packing methods ------------------------------------------------------------------------

	const int Spent = 9999;
	const int Leaf = 10000;

	/// <summary>
	/// The stream carries only a count for each possible value, not a tree. The tree is rebuilt by
	/// repeatedly joining the two least frequent entries, and the result depends on exactly how ties
	/// are broken and where joined nodes are kept, so this follows the game's procedure step for step:
	/// nodes live in the same table as the values, a join reuses the slot of one of its halves when that
	/// half is a bare value, and otherwise takes the first slot that has been used up.
	/// </summary>
	static void Huffman( BitReader bits, int[] dst, int at, int count, int values )
	{
		if ( values < 2 ) throw new InvalidDataException( "Huffman table too small" );

		var weight = new int[values];
		for ( int i = 0; i < values; i++ ) weight[i] = bits.Read( 8 );

		var zero = new int[values];
		var one = new int[values];
		Array.Fill( zero, -1 );
		Array.Fill( one, -1 );

		int root = -1;
		while ( PickTwo( weight, out int a, out int b ) )
		{
			int sum = weight[a] + weight[b];
			if ( sum == 0 ) sum = 1;
			sum &= 0xFFFF;
			weight[a] = Spent;
			weight[b] = Spent;

			bool aBare = zero[a] < 0 && one[a] < 0;
			bool bBare = zero[b] < 0 && one[b] < 0;

			if ( aBare )
			{
				zero[a] = a + Leaf;
				one[a] = bBare ? b + Leaf : b;
				weight[a] = sum;
				root = a;
			}
			else if ( bBare )
			{
				zero[b] = b + Leaf;
				one[b] = a;
				weight[b] = sum;
				root = b;
			}
			else
			{
				int slot = 0;
				while ( slot < values && (zero[slot] >= 0 || one[slot] >= 0 || weight[slot] < Spent) ) slot++;
				if ( slot == values ) throw new InvalidDataException( "Huffman table could not be built" );
				zero[slot] = a;
				one[slot] = b;
				weight[slot] = sum;
				root = slot;
			}
		}

		if ( root < 0 ) throw new InvalidDataException( "Huffman table is empty" );

		for ( int i = 0; i < count; i++ )
		{
			int node = root;
			while ( node < Leaf )
			{
				node = bits.Read( 1 ) == 0 ? zero[node] : one[node];
				if ( node < 0 ) throw new InvalidDataException( "Huffman code leads nowhere" );
			}
			dst[at + i] = node - Leaf;
		}
	}

	/// <summary>
	/// The game's way of finding the two lightest entries. It is not quite "the two smallest": which of
	/// the pair a new low replaces depends on how the two currently compare. False when fewer than two
	/// entries are left.
	/// </summary>
	static bool PickTwo( int[] weight, out int a, out int b )
	{
		int low1 = Spent, low2 = Spent;
		a = b = -1;

		for ( int i = 0; i < weight.Length; i++ )
		{
			int w = weight[i];
			if ( w < low1 )
			{
				if ( low2 < low1 ) { low1 = w; a = i; }
				else { low2 = w; b = i; }
			}
			else if ( w < low2 )
			{
				low2 = w;
				b = i;
			}
		}

		return low1 != Spent && low2 != Spent;
	}

	/// <summary>
	/// A ten-bit header gives the sizes of the distance field, the length field and each block. Then a
	/// 0 bit introduces one literal block and a 1 bit a copy of earlier blocks. Copies shorter than a
	/// break-even length are never stored, so stored lengths count up from that length, and every copy
	/// is followed directly by a literal with no marker bit.
	/// </summary>
	static void RunLength( BitReader bits, int[] dst, int total )
	{
		int distanceBits = bits.Read( 3 );
		int lengthBits = bits.Read( 3 );
		int blockBits = bits.Read( 4 );

		int shortest = 0;
		for ( int cost = distanceBits + lengthBits + blockBits + 1; cost > 0; cost -= blockBits + 1 ) shortest++;

		int done = 0;
		while ( done < total )
		{
			if ( bits.Read( 1 ) == 0 )
			{
				dst[done++] = bits.Read( blockBits );
				continue;
			}

			int from = done - bits.Read( distanceBits ) - 1;
			int length = bits.Read( lengthBits ) + shortest;
			if ( from < 0 || done + length + 1 > dst.Length ) throw new InvalidDataException( "run-length copy out of range" );

			for ( int i = 0; i < length; i++ ) dst[done++] = dst[from + i];
			dst[done++] = bits.Read( blockBits );
		}
	}

	/// <summary>
	/// Values were stored as differences from a prediction made from the neighbours already decoded
	/// (left, above, above-left). The planes are treated as one tall image, so the first row of one
	/// channel predicts from the last row of the channel before it.
	/// </summary>
	static void Unpredict( int[] p, int width, int height, int method, int size )
	{
		for ( int y = 0; y < height; y++ )
		{
			for ( int x = 0; x < width; x++ )
			{
				int i = y * width + x;
				int left = x > 0 ? p[i - 1] : 0;
				int above = y > 0 ? p[i - width] : 0;
				int corner = x > 0 && y > 0 ? p[i - width - 1] : 0;

				int guess = method switch
				{
					0 => left,
					1 => above,
					2 => corner,
					3 => left + above - corner,
					4 => (above - corner) / 2 + left,
					5 => (left - corner) / 2 + above,
					6 => (left + above) / 2,
					_ => int.MinValue,
				};

				if ( guess != int.MinValue ) p[i] = (p[i] + size * 2 + guess) % size;
			}
		}
	}
}
