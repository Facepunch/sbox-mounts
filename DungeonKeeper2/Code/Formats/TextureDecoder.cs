using System.Buffers.Binary;

namespace DungeonKeeper2;

/// <summary>
/// Decodes the images of the engine texture cache. They are stored as 8x8 DCT blocks of full resolution
/// luma, two chroma planes and an optional alpha plane, with coefficients coded the way MPEG-1 codes them:
/// a delta coded DC per plane, then run/level pairs in zigzag order. The coefficients are not quantised.
/// </summary>
static class TextureDecoder
{
	const int EndOfBlock = 0;
	const int Escape = 255;

	/// <summary>
	/// MPEG-1's DCT coefficient codes as (bits, code, advance, level): how far the coefficient is along the
	/// zigzag from the previous one, and its magnitude. A sign bit follows every code but the two markers.
	/// </summary>
	static readonly (int Bits, int Code, int Advance, int Level)[] CoefficientCodes =
	[
		( 2, 0x0002, 0, 0 ), ( 2, 0x0003, 1, 1 ), ( 3, 0x0003, 2, 1 ), ( 4, 0x0004, 1, 2 ),
		( 4, 0x0005, 3, 1 ), ( 5, 0x0005, 1, 3 ), ( 5, 0x0006, 5, 1 ), ( 5, 0x0007, 4, 1 ),
		( 6, 0x0001, 255, 0 ), ( 6, 0x0004, 8, 1 ), ( 6, 0x0005, 7, 1 ), ( 6, 0x0006, 2, 2 ),
		( 6, 0x0007, 6, 1 ), ( 7, 0x0004, 3, 2 ), ( 7, 0x0005, 10, 1 ), ( 7, 0x0006, 1, 4 ),
		( 7, 0x0007, 9, 1 ), ( 8, 0x0020, 14, 1 ), ( 8, 0x0021, 1, 6 ), ( 8, 0x0022, 13, 1 ),
		( 8, 0x0023, 12, 1 ), ( 8, 0x0024, 4, 2 ), ( 8, 0x0025, 2, 3 ), ( 8, 0x0026, 1, 5 ),
		( 8, 0x0027, 11, 1 ), ( 10, 0x0008, 17, 1 ), ( 10, 0x0009, 6, 2 ), ( 10, 0x000A, 1, 7 ),
		( 10, 0x000B, 3, 3 ), ( 10, 0x000C, 2, 4 ), ( 10, 0x000D, 16, 1 ), ( 10, 0x000E, 15, 1 ),
		( 10, 0x000F, 5, 2 ), ( 12, 0x0010, 1, 11 ), ( 12, 0x0011, 9, 2 ), ( 12, 0x0012, 5, 3 ),
		( 12, 0x0013, 1, 10 ), ( 12, 0x0014, 3, 4 ), ( 12, 0x0015, 8, 2 ), ( 12, 0x0016, 22, 1 ),
		( 12, 0x0017, 21, 1 ), ( 12, 0x0018, 1, 9 ), ( 12, 0x0019, 20, 1 ), ( 12, 0x001A, 19, 1 ),
		( 12, 0x001B, 2, 5 ), ( 12, 0x001C, 4, 3 ), ( 12, 0x001D, 1, 8 ), ( 12, 0x001E, 7, 2 ),
		( 12, 0x001F, 18, 1 ), ( 13, 0x0010, 11, 2 ), ( 13, 0x0011, 10, 2 ), ( 13, 0x0012, 6, 3 ),
		( 13, 0x0013, 4, 4 ), ( 13, 0x0014, 3, 5 ), ( 13, 0x0015, 2, 7 ), ( 13, 0x0016, 2, 6 ),
		( 13, 0x0017, 1, 15 ), ( 13, 0x0018, 1, 14 ), ( 13, 0x0019, 1, 13 ), ( 13, 0x001A, 1, 12 ),
		( 13, 0x001B, 27, 1 ), ( 13, 0x001C, 26, 1 ), ( 13, 0x001D, 25, 1 ), ( 13, 0x001E, 24, 1 ),
		( 13, 0x001F, 23, 1 ), ( 14, 0x0010, 1, 31 ), ( 14, 0x0011, 1, 30 ), ( 14, 0x0012, 1, 29 ),
		( 14, 0x0013, 1, 28 ), ( 14, 0x0014, 1, 27 ), ( 14, 0x0015, 1, 26 ), ( 14, 0x0016, 1, 25 ),
		( 14, 0x0017, 1, 24 ), ( 14, 0x0018, 1, 23 ), ( 14, 0x0019, 1, 22 ), ( 14, 0x001A, 1, 21 ),
		( 14, 0x001B, 1, 20 ), ( 14, 0x001C, 1, 19 ), ( 14, 0x001D, 1, 18 ), ( 14, 0x001E, 1, 17 ),
		( 14, 0x001F, 1, 16 ), ( 15, 0x0010, 1, 40 ), ( 15, 0x0011, 1, 39 ), ( 15, 0x0012, 1, 38 ),
		( 15, 0x0013, 1, 37 ), ( 15, 0x0014, 1, 36 ), ( 15, 0x0015, 1, 35 ), ( 15, 0x0016, 1, 34 ),
		( 15, 0x0017, 1, 33 ), ( 15, 0x0018, 1, 32 ), ( 15, 0x0019, 2, 14 ), ( 15, 0x001A, 2, 13 ),
		( 15, 0x001B, 2, 12 ), ( 15, 0x001C, 2, 11 ), ( 15, 0x001D, 2, 10 ), ( 15, 0x001E, 2, 9 ),
		( 15, 0x001F, 2, 8 ), ( 16, 0x0010, 2, 18 ), ( 16, 0x0011, 2, 17 ), ( 16, 0x0012, 2, 16 ),
		( 16, 0x0013, 2, 15 ), ( 16, 0x0014, 7, 3 ), ( 16, 0x0015, 17, 2 ), ( 16, 0x0016, 16, 2 ),
		( 16, 0x0017, 15, 2 ), ( 16, 0x0018, 14, 2 ), ( 16, 0x0019, 13, 2 ), ( 16, 0x001A, 12, 2 ),
		( 16, 0x001B, 32, 1 ), ( 16, 0x001C, 31, 1 ), ( 16, 0x001D, 30, 1 ), ( 16, 0x001E, 29, 1 ),
		( 16, 0x001F, 28, 1 ),
	];

	/// <summary>Coefficient codes by the next 16 bits of the stream, packed as bits, advance and level.</summary>
	static readonly int[] CoefficientLookup = BuildCoefficientLookup();

	static readonly byte[] ZigZag =
	[
		0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
		12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
		35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
		58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63
	];

	/// <summary>
	/// The inverse DCT's basis, [sample, frequency]. Scaled so a lone DC coefficient is the sample value.
	/// </summary>
	static readonly float[] Basis = BuildBasis();

	static int[] BuildCoefficientLookup()
	{
		var lookup = new int[1 << 16];

		foreach ( var (bits, code, advance, level) in CoefficientCodes )
		{
			int first = code << (16 - bits);
			int packed = (bits << 16) | (advance << 8) | level;

			for ( int i = 0; i < 1 << (16 - bits); i++ )
				lookup[first + i] = packed;
		}

		return lookup;
	}

	static float[] BuildBasis()
	{
		var basis = new float[64];

		for ( int sample = 0; sample < 8; sample++ )
		{
			for ( int frequency = 0; frequency < 8; frequency++ )
			{
				double scale = frequency == 0 ? 1.0 : Math.Sqrt( 2.0 );
				basis[sample * 8 + frequency] = (float)(scale * Math.Cos( (2 * sample + 1) * frequency * Math.PI / 16.0 ));
			}
		}

		return basis;
	}

	/// <summary>The stream is a run of little endian 32-bit words, read from each word's top bit down.</summary>
	ref struct BitReader( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> _data = data;
		int _position;
		ulong _buffer;
		int _available;

		void Fill()
		{
			while ( _available <= 32 )
			{
				uint word = _position + 4 <= _data.Length ? BinaryPrimitives.ReadUInt32LittleEndian( _data[_position..] ) : 0;
				_position += 4;
				_buffer = (_buffer << 32) | word;
				_available += 32;
			}
		}

		public int Peek( int bits )
		{
			Fill();
			return (int)((_buffer >> (_available - bits)) & ((1u << bits) - 1));
		}

		public void Skip( int bits ) => _available -= bits;

		public int Read( int bits )
		{
			int value = Peek( bits );
			_available -= bits;
			return value;
		}

		/// <summary>True once more bits have been read than the stream holds.</summary>
		public readonly bool Overrun => _position - _available / 8 > _data.Length + 4;
	}

	/// <summary>Decode an image to RGBA.</summary>
	public static byte[] Decode( ReadOnlySpan<byte> data, int width, int height, bool hasAlpha )
	{
		if ( width <= 0 || height <= 0 || width > 4096 || height > 4096 )
			throw new InvalidDataException( $"Bad texture size {width}x{height}" );

		var pixels = new byte[width * height * 4];
		var bits = new BitReader( data );
		int planeCount = hasAlpha ? 4 : 3;

		Span<int> dc = stackalloc int[4];
		Span<float> coefficients = stackalloc float[64];
		Span<float> rows = stackalloc float[64];
		Span<float> planes = stackalloc float[4 * 64];
		planes.Fill( 255f );

		for ( int blockY = 0; blockY < height; blockY += 8 )
		{
			for ( int blockX = 0; blockX < width; blockX += 8 )
			{
				for ( int plane = 0; plane < planeCount; plane++ )
				{
					// Each plane predicts its DC from its previous block
					dc[plane] += ReadDcDelta( ref bits );
					ReadBlock( ref bits, dc[plane], coefficients, rows, planes.Slice( plane * 64, 64 ) );
				}

				if ( bits.Overrun )
					throw new InvalidDataException( "Texture data ended early" );

				WriteBlock( planes, pixels, width, height, blockX, blockY );
			}
		}

		return pixels;
	}

	/// <summary>A size code, then that many bits of difference in the usual JPEG and MPEG form.</summary>
	static int ReadDcDelta( ref BitReader bits )
	{
		int next = bits.Peek( 8 );
		int size;

		if ( next < 0xC0 )
		{
			// 00, 01 and 10 are sizes 0, 1 and 2
			size = next >> 6;
			bits.Skip( 2 );
		}
		else
		{
			// A run of ones ended by a zero
			int ones = 2;
			while ( ones < 8 && (next & (0x80 >> ones)) != 0 )
				ones++;

			if ( ones == 8 )
				throw new InvalidDataException( "Bad DC size code" );

			size = ones + 1;
			bits.Skip( ones + 1 );
		}

		if ( size == 0 )
			return 0;

		int value = bits.Read( size );
		return (value & (1 << (size - 1))) != 0 ? value : value - ((1 << size) - 1);
	}

	static void ReadBlock( ref BitReader bits, int dc, scoped Span<float> coefficients, scoped Span<float> rows, scoped Span<float> samples )
	{
		coefficients.Clear();
		coefficients[0] = dc;

		int index = 0;

		while ( true )
		{
			int entry = CoefficientLookup[bits.Peek( 16 )];
			int length = entry >> 16;
			if ( length == 0 )
				throw new InvalidDataException( "Bad coefficient code" );

			bits.Skip( length );

			int advance = (entry >> 8) & 0xFF;
			int level = entry & 0xFF;

			if ( advance == EndOfBlock )
				break;

			if ( advance == Escape )
			{
				// A run of zeroes and a signed level, with a second byte for levels beyond a byte
				index += bits.Read( 6 ) + 1;
				level = (sbyte)bits.Read( 8 );

				if ( level == 0 )
					level = bits.Read( 8 );
				else if ( level == -128 )
					level = bits.Read( 8 ) - 256;
			}
			else
			{
				index += advance;
				if ( bits.Read( 1 ) != 0 )
					level = -level;
			}

			if ( index > 63 )
				throw new InvalidDataException( "Coefficient past the end of its block" );

			coefficients[ZigZag[index]] = level;
		}

		if ( index == 0 )
		{
			samples.Fill( dc );
			return;
		}

		InverseDct( coefficients, rows, samples );
	}

	static void InverseDct( Span<float> coefficients, Span<float> rows, Span<float> samples )
	{
		// Horizontal pass, one row of coefficients at a time
		for ( int v = 0; v < 8; v++ )
		{
			var input = coefficients.Slice( v * 8, 8 );
			var output = rows.Slice( v * 8, 8 );

			for ( int x = 0; x < 8; x++ )
			{
				float sum = 0f;
				for ( int u = 0; u < 8; u++ )
					sum += input[u] * Basis[x * 8 + u];

				output[x] = sum;
			}
		}

		// Vertical pass
		for ( int y = 0; y < 8; y++ )
		{
			for ( int x = 0; x < 8; x++ )
			{
				float sum = 0f;
				for ( int v = 0; v < 8; v++ )
					sum += rows[v * 8 + x] * Basis[y * 8 + v];

				samples[y * 8 + x] = sum;
			}
		}
	}

	/// <summary>Convert a block from studio range YCbCr and store the part of it that is inside the image.</summary>
	static void WriteBlock( ReadOnlySpan<float> planes, byte[] pixels, int width, int height, int blockX, int blockY )
	{
		int columns = Math.Min( 8, width - blockX );
		int lines = Math.Min( 8, height - blockY );

		for ( int y = 0; y < lines; y++ )
		{
			int output = ((blockY + y) * width + blockX) * 4;

			for ( int x = 0; x < columns; x++ )
			{
				int i = y * 8 + x;
				float luma = 1.169f * (planes[i] - 16f);
				float cb = planes[64 + i] - 128f;
				float cr = planes[128 + i] - 128f;

				pixels[output++] = ToByte( luma + 1.602f * cr );
				pixels[output++] = ToByte( luma - 0.391f * cb - 0.813f * cr );
				pixels[output++] = ToByte( luma + 2.025f * cb );
				pixels[output++] = ToByte( planes[192 + i] );
			}
		}
	}

	static byte ToByte( float value ) => (byte)Math.Clamp( (int)MathF.Floor( value ), 0, 255 );
}
