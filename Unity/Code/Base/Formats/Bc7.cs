namespace Unity;

/// <summary>Decodes BC7 blocks into pixels, for textures read on the CPU: the engine can't read BC7 back.</summary>
internal static class Bc7
{
	// Per mode: subsets, partition bits, rotation bits, index selection bits, colour bits, alpha bits, endpoint p-bits,
	// shared p-bits, index bits and second index bits.
	static readonly (int Subsets, int Partition, int Rotation, int Selection, int Color, int Alpha, int EndpointP, int SharedP, int Index, int Index2)[] Modes =
	[
		(3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
		(2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
		(3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
		(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
		(1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
		(1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
		(1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
		(2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
	];

	static readonly byte[][] Weights =
	[
		null, null,
		[0, 21, 43, 64],
		[0, 9, 18, 27, 37, 46, 55, 64],
		[0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64],
	];

	/// <summary>A mip's pixels, rows in the order its blocks are stored.</summary>
	public static Color32[] Decode( ReadOnlySpan<byte> data, int width, int height )
	{
		var pixels = new Color32[width * height];
		Span<Color32> block = stackalloc Color32[16];
		int across = (width + 3) / 4, down = (height + 3) / 4;
		for ( int by = 0; by < down; by++ )
			for ( int bx = 0; bx < across; bx++ )
			{
				int offset = (by * across + bx) * 16;
				if ( offset + 16 > data.Length ) return pixels;
				DecodeBlock( data.Slice( offset, 16 ), block );
				for ( int y = 0; y < 4 && by * 4 + y < height; y++ )
					for ( int x = 0; x < 4 && bx * 4 + x < width; x++ )
						pixels[(by * 4 + y) * width + bx * 4 + x] = block[y * 4 + x];
			}
		return pixels;
	}

	ref struct Bits( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> data = data;
		int position;

		public int Read( int count )
		{
			int value = 0;
			for ( int i = 0; i < count; i++, position++ )
				value |= (data[position >> 3] >> (position & 7) & 1) << i;
			return value;
		}
	}

	static void DecodeBlock( ReadOnlySpan<byte> data, Span<Color32> output )
	{
		int mode = 0;
		while ( mode < 8 && (data[0] >> mode & 1) == 0 ) mode++;
		if ( mode == 8 )
		{
			// Reserved: transparent black, as on the GPU.
			output.Fill( new Color32( 0, 0, 0, 0 ) );
			return;
		}

		var m = Modes[mode];
		var bits = new Bits( data );
		bits.Read( mode + 1 );
		int partition = bits.Read( m.Partition );
		int rotation = bits.Read( m.Rotation );
		int selection = bits.Read( m.Selection );

		// Endpoints by subset and end, then channel: red, green and blue for each, then alpha.
		Span<int> ends = stackalloc int[3 * 2 * 4];
		int count = m.Subsets * 2;
		for ( int c = 0; c < 3; c++ )
			for ( int e = 0; e < count; e++ )
				ends[e * 4 + c] = bits.Read( m.Color );
		for ( int e = 0; e < count; e++ )
			ends[e * 4 + 3] = m.Alpha > 0 ? bits.Read( m.Alpha ) : 255;

		int colorBits = m.Color, alphaBits = m.Alpha;
		if ( m.EndpointP > 0 || m.SharedP > 0 )
		{
			Span<int> p = stackalloc int[6];
			for ( int e = 0; e < count; e++ )
				p[e] = m.EndpointP > 0 ? bits.Read( 1 ) : 0;
			if ( m.SharedP > 0 )
				for ( int s = 0; s < m.Subsets; s++ )
					p[s * 2] = p[s * 2 + 1] = bits.Read( 1 );
			for ( int e = 0; e < count; e++ )
				for ( int c = 0; c < 4; c++ )
					if ( c < 3 || alphaBits > 0 ) ends[e * 4 + c] = ends[e * 4 + c] << 1 | p[e];
			colorBits++;
			if ( alphaBits > 0 ) alphaBits++;
		}
		for ( int e = 0; e < count; e++ )
		{
			for ( int c = 0; c < 3; c++ ) ends[e * 4 + c] = Expand( ends[e * 4 + c], colorBits );
			if ( alphaBits > 0 ) ends[e * 4 + 3] = Expand( ends[e * 4 + 3], alphaBits );
		}

		Span<int> subset = stackalloc int[16];
		for ( int i = 0; i < 16; i++ )
			subset[i] = m.Subsets switch
			{
				2 => Two[partition] >> i & 1,
				3 => (int)(Three[partition] >> (i * 2) & 3),
				_ => 0
			};

		// Each subset's anchor pixel, from the tables, leaves out its index's top bit, which is always zero.
		Span<int> first = stackalloc int[16];
		Span<int> second = stackalloc int[16];
		for ( int i = 0; i < 16; i++ )
			first[i] = bits.Read( m.Index - (IsAnchor( i, m.Subsets, partition ) ? 1 : 0) );
		if ( m.Index2 > 0 )
			for ( int i = 0; i < 16; i++ )
				second[i] = bits.Read( m.Index2 - (i == 0 ? 1 : 0) );

		for ( int i = 0; i < 16; i++ )
		{
			int s = subset[i] * 2;
			int colorIndex = first[i], alphaIndex = m.Index2 > 0 ? second[i] : first[i];
			int colorWidth = m.Index, alphaWidth = m.Index2 > 0 ? m.Index2 : m.Index;
			if ( selection == 1 )
			{
				(colorIndex, alphaIndex) = (alphaIndex, colorIndex);
				(colorWidth, alphaWidth) = (alphaWidth, colorWidth);
			}
			int cw = Weights[colorWidth][colorIndex], aw = Weights[alphaWidth][alphaIndex];
			int r = Lerp( ends[s * 4], ends[s * 4 + 4], cw );
			int g = Lerp( ends[s * 4 + 1], ends[s * 4 + 5], cw );
			int b = Lerp( ends[s * 4 + 2], ends[s * 4 + 6], cw );
			int a = Lerp( ends[s * 4 + 3], ends[s * 4 + 7], aw );
			switch ( rotation )
			{
				case 1: (a, r) = (r, a); break;
				case 2: (a, g) = (g, a); break;
				case 3: (a, b) = (b, a); break;
			}
			output[i] = new Color32( (byte)r, (byte)g, (byte)b, (byte)a );
		}
	}

	static bool IsAnchor( int pixel, int subsets, int partition ) => pixel == 0 || subsets switch
	{
		2 => pixel == TwoAnchor[partition],
		3 => pixel == ThreeAnchor2[partition] || pixel == ThreeAnchor3[partition],
		_ => false
	};

	static int Expand( int value, int bits ) => value << (8 - bits) | value >> (2 * bits - 8);
	static int Lerp( int a, int b, int weight ) => ((64 - weight) * a + weight * b + 32) >> 6;

	// Which subset each pixel is in, a bit or two per pixel, and the pixels whose index leaves out its top bit.
	static readonly ushort[] Two =
	[
		0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80,
		0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
		0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE,
		0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
		0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A,
		0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
		0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C,
		0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22
	];
	static readonly uint[] Three =
	[
		0xAA685050, 0x6A5A5040, 0x5A5A4200, 0x5450A0A8, 0xA5A50000, 0xA0A05050, 0x5555A0A0, 0x5A5A5050,
		0xAA550000, 0xAA555500, 0xAAAA5500, 0x90909090, 0x94949494, 0xA4A4A4A4, 0xA9A59450, 0x2A0A4250,
		0xA5945040, 0x0A425054, 0xA5A5A500, 0x55A0A0A0, 0xA8A85454, 0x6A6A4040, 0xA4A45000, 0x1A1A0500,
		0x0050A4A4, 0xAAA59090, 0x14696914, 0x69691400, 0xA08585A0, 0xAA821414, 0x50A4A450, 0x6A5A0200,
		0xA9A58000, 0x5090A0A8, 0xA8A09050, 0x24242424, 0x00AA5500, 0x24924924, 0x24499224, 0x50A50A50,
		0x500AA550, 0xAAAA4444, 0x66660000, 0xA5A0A5A0, 0x50A050A0, 0x69286928, 0x44AAAA44, 0x66666600,
		0xAA444444, 0x54A854A8, 0x95809580, 0x96969600, 0xA85454A8, 0x80959580, 0xAA141414, 0x96960000,
		0xAAAA1414, 0xA05050A0, 0xA0A5A5A0, 0x96000000, 0x40804080, 0xA9A8A9A8, 0xAAAAAA44, 0x2A4A5254
	];
	static readonly byte[] TwoAnchor =
	[
		15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
		15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
		15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
		6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15
	];
	static readonly byte[] ThreeAnchor2 =
	[
		3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
		3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
		8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
		3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3
	];
	static readonly byte[] ThreeAnchor3 =
	[
		15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
		15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
		15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
		15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8
	];
}
