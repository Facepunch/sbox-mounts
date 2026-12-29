using System;
using System.IO;
using System.IO.Compression;
using TheSims4.Resources;

namespace TheSims4.Textures;

public sealed class DecodedImage
{
	public required int Width { get; init; }
	public required int Height { get; init; }
	/// <summary>RGBA8, row-major, top row first.</summary>
	public required byte[] Rgba { get; init; }
}

public static class ImageDecoders
{
	public static DecodedImage? Decode( byte[] payload, uint resourceType )
	{
		try
		{
			if ( resourceType == ResourceTypes.Rle2Image || resourceType == ResourceTypes.RlesImage )
				return RleImageDecoder.Decode( payload );
			return DecodeAny( payload );
		}
		catch ( InvalidDataException ) { return null; }
		catch ( NotSupportedException ) { return null; }
	}

	static DecodedImage? DecodeAny( byte[] payload )
	{
		if ( payload.Length >= 8 && payload[0] == (byte)'D' && payload[1] == (byte)'D' && payload[2] == (byte)'S' && payload[3] == (byte)' ')
			return DdsDecode( payload );
		if ( payload.Length >= 8 && payload[1] == (byte)'P' && payload[2] == (byte)'N' && payload[3] == (byte)'G' )
			return PngDecode( payload );
		// DDS payloads from DST resources keep the "DDS " signature; anything else is unsupported in v1.
		return null;
	}

	// ---------- DDS (BC1/BC2/BC3 + uncompressed), with DST1/DST5 channel de-shuffle ----------

	const uint FourCcDxt1 = 0x31545844u, FourCcDxt3 = 0x33545844u, FourCcDxt5 = 0x35545844u;
	const uint FourCcDst1 = 0x31545344u, FourCcDst5 = 0x35545344u;

	static DecodedImage DdsDecode( byte[] data )
	{
		if ( data.Length < 128 ) throw new InvalidDataException( "DDS too short" );
		using var r = new BinaryReader( new MemoryStream( data ) );
		r.ReadBytes( 4 ); // magic
		r.ReadUInt32(); // header size
		r.ReadUInt32(); // flags
		int height = r.ReadInt32();
		int width = r.ReadInt32();
		r.ReadBytes( 52 ); // pitch, depth, mipcount, reserved, pixelformat size+flags... (see offsets below)
		// Current offset: 8 hdr + 8 dwSize/dwFlags + 8 h/w + 52 = 76. Pixelformat: size@76, flags@80, fourcc@84.
		uint fourcc = BitConverter.ToUInt32( data, 84 );
		uint bitCount = BitConverter.ToUInt32( data, 88 );
		uint maskR = BitConverter.ToUInt32( data, 92 );
		uint maskG = BitConverter.ToUInt32( data, 96 );
		uint maskB = BitConverter.ToUInt32( data, 100 );
		uint maskA = BitConverter.ToUInt32( data, 104 );
		if ( width <= 0 || height <= 0 || width > 16384 || height > 16384 )
			throw new InvalidDataException( $"Bad DDS dimensions {width}x{height}" );

		byte[] pixelsData = data;
		if ( fourcc == FourCcDst1 || fourcc == FourCcDst5 )
		{
			pixelsData = UnshuffleDst( data, fourcc );
			fourcc = fourcc == FourCcDst1 ? FourCcDxt1 : FourCcDxt5;
		}
		else if ( fourcc == 861164356u ) // DST3: no samples in reference implementation
		{
			throw new NotSupportedException( "DST3" );
		}

		var rgba = new byte[(long)width * height * 4];
		if ( fourcc == FourCcDxt1 ) DecodeBc1( pixelsData, 128, width, height, rgba );
		else if ( fourcc == FourCcDxt3 ) DecodeBc2( pixelsData, 128, width, height, rgba );
		else if ( fourcc == FourCcDxt5 ) DecodeBc3( pixelsData, 128, width, height, rgba );
		else if ( fourcc == 0 ) DecodeUncompressed( pixelsData, 128, width, height, bitCount, maskR, maskG, maskB, maskA, rgba );
		else throw new NotSupportedException( $"DDS FourCC 0x{fourcc:X8}" );
		return new DecodedImage { Width = width, Height = height, Rgba = rgba };
	}

	/// <summary>Decode a standalone BC3 block buffer (e.g. from RLE2/RLES expansion).</summary>
	internal static DecodedImage DecodeBc3Blocks( byte[] blocks, int width, int height )
	{
		var rgba = new byte[(long)width * height * 4];
		DecodeBc3( blocks, 0, width, height, rgba );
		return new DecodedImage { Width = width, Height = height, Rgba = rgba };
	}

	static byte[] UnshuffleDst( byte[] data, uint fourcc )
	{
		int num = data.Length - 128;
		var output = new byte[data.Length];
		Array.Copy( data, output, 128 );
		BitConverter.TryWriteBytes( output.AsSpan( 84, 4 ), fourcc == FourCcDst1 ? FourCcDxt1 : FourCcDxt5 );
		if ( fourcc == FourCcDst1 )
		{
			if ( num % 8 != 0 ) throw new InvalidDataException( "DST1 size not multiple of 8" );
			int blocks = num / 2 / 4;
			for ( int i = 0; i < blocks; i++ )
			{
				Array.Copy( data, 128 + i * 4, output, 128 + i * 8, 4 );
				Array.Copy( data, 128 + ( num / 2 ) + i * 4, output, 128 + i * 8 + 4, 4 );
			}
		}
		else
		{
			if ( num % 16 != 0 ) throw new InvalidDataException( "DST5 size not multiple of 16" );
			int blocks = num / 16;
			int p0 = 128, p1 = p0 + num / 8, p2 = p1 + num / 4, p3 = p2 + ( 6 * num / 16 );
			for ( int i = 0; i < blocks; i++ )
			{
				Array.Copy( data, p0 + i * 2, output, 128 + i * 16, 2 );
				Array.Copy( data, p2 + i * 6, output, 128 + i * 16 + 2, 6 );
				Array.Copy( data, p1 + i * 4, output, 128 + i * 16 + 8, 4 );
				Array.Copy( data, p3 + i * 4, output, 128 + i * 16 + 12, 4 );
			}
		}
		return output;
	}

	static (float, float, float) Rgb565F( ushort c )
	{
		return ( ( ( c >> 11 ) & 0x1F ) / 31f, ( ( c >> 5 ) & 0x3F ) / 63f, ( c & 0x1F ) / 31f );
	}

	static byte ToByte( float v ) => (byte)Math.Clamp( MathF.Round( v * 255f ), 0f, 255f );

	static void SetPixel( byte[] rgba, int w, int h, int x, int y, byte r, byte g, byte b, byte a )
	{
		if ( x >= w || y >= h ) return;
		int o = ( y * w + x ) * 4;
		rgba[o] = r; rgba[o + 1] = g; rgba[o + 2] = b; rgba[o + 3] = a;
	}

	static void DecodeBc1( byte[] data, int offset, int w, int h, byte[] rgba )
	{
		int blocksX = ( w + 3 ) / 4, blocksY = ( h + 3 ) / 4;
		for ( int by = 0; by < blocksY; by++ )
			for ( int bx = 0; bx < blocksX; bx++ )
			{
				int o = offset + ( by * blocksX + bx ) * 8;
				if ( o + 8 > data.Length ) return;
				ushort c0 = BitConverter.ToUInt16( data, o ), c1 = BitConverter.ToUInt16( data, o + 2 );
				uint bits = BitConverter.ToUInt32( data, o + 4 );
				var (r0, g0, b0) = Rgb565F( c0 );
				var (r1, g1, b1) = Rgb565F( c1 );
				bool transp = c0 <= c1;
				var colors = new (float r, float g, float b, byte a)[4]
				{
					(r0, g0, b0, 255), (r1, g1, b1, 255),
					(( 2 * r0 + r1 ) / 3f, ( 2 * g0 + g1 ) / 3f, ( 2 * b0 + b1 ) / 3f, (byte)255),
					transp ? (0f, 0f, 0f, (byte)0) : (( r0 + 2 * r1 ) / 3f, ( g0 + 2 * g1 ) / 3f, ( b0 + 2 * b1 ) / 3f, (byte)255),
				};
				for ( int i = 0; i < 16; i++ )
				{
					var col = colors[( bits >> ( i * 2 ) ) & 3];
					SetPixel( rgba, w, h, bx * 4 + ( i % 4 ), by * 4 + ( i / 4 ), ToByte( col.r ), ToByte( col.g ), ToByte( col.b ), col.a );
				}
			}
	}

	static void DecodeBcColors( byte[] data, int o, int w, int h, int bx, int by, byte[] rgba, int alphaOffset )
	{
		// BC2/BC3 color part at o+8 (BC2) handled by caller via indices/color offsets.
		_ = alphaOffset;
	}

	static (float r, float g, float b)[] MixColors( float r0, float g0, float b0, float r1, float g1, float b1 ) => new[]
	{
		(r0, g0, b0), (r1, g1, b1),
		(( 2 * r0 + r1 ) / 3f, ( 2 * g0 + g1 ) / 3f, ( 2 * b0 + b1 ) / 3f),
		(( r0 + 2 * r1 ) / 3f, ( g0 + 2 * g1 ) / 3f, ( b0 + 2 * b1 ) / 3f),
	};

	static void DecodeBc2( byte[] data, int offset, int w, int h, byte[] rgba )
	{
		int blocksX = ( w + 3 ) / 4, blocksY = ( h + 3 ) / 4;
		for ( int by = 0; by < blocksY; by++ )
			for ( int bx = 0; bx < blocksX; bx++ )
			{
				int o = offset + ( by * blocksX + bx ) * 16;
				if ( o + 16 > data.Length ) return;
				ushort c0 = BitConverter.ToUInt16( data, o + 8 ), c1 = BitConverter.ToUInt16( data, o + 10 );
				uint bits = BitConverter.ToUInt32( data, o + 12 );
				var (r0, g0, b0) = Rgb565F( c0 );
				var (r1, g1, b1) = Rgb565F( c1 );
				var colors = MixColors( r0, g0, b0, r1, g1, b1 );
				for ( int i = 0; i < 16; i++ )
				{
					int a4 = ( data[o + ( i / 2 ) ] >> ( ( i % 2 ) * 4 ) ) & 0xF;
					var col = colors[( bits >> ( i * 2 ) ) & 3];
					SetPixel( rgba, w, h, bx * 4 + ( i % 4 ), by * 4 + ( i / 4 ), ToByte( col.r ), ToByte( col.g ), ToByte( col.b ), (byte)( a4 * 17 ) );
				}
			}
	}

	static void DecodeBc3( byte[] data, int offset, int w, int h, byte[] rgba )
	{
		int blocksX = ( w + 3 ) / 4, blocksY = ( h + 3 ) / 4;
		for ( int by = 0; by < blocksY; by++ )
			for ( int bx = 0; bx < blocksX; bx++ )
			{
				int o = offset + ( by * blocksX + bx ) * 16;
				if ( o + 16 > data.Length ) return;
				byte a0 = data[o], a1 = data[o + 1];
				ulong alphaBits = 0;
				for ( int i = 0; i < 6; i++ ) alphaBits |= (ulong)data[o + 2 + i] << ( i * 8 );
				var alphas = new byte[8];
				alphas[0] = a0; alphas[1] = a1;
				if ( a0 > a1 )
				{
					for ( int i = 1; i <= 6; i++ ) alphas[i + 1] = (byte)( ( ( 7 - i ) * a0 + i * a1 ) / 7 );
				}
				else
				{
					for ( int i = 1; i <= 4; i++ ) alphas[i + 1] = (byte)( ( ( 5 - i ) * a0 + i * a1 ) / 5 );
					alphas[6] = 0; alphas[7] = 255;
				}
				ushort c0 = BitConverter.ToUInt16( data, o + 8 ), c1 = BitConverter.ToUInt16( data, o + 10 );
				uint bits = BitConverter.ToUInt32( data, o + 12 );
				var (r0, g0, b0) = Rgb565F( c0 );
				var (r1, g1, b1) = Rgb565F( c1 );
				var colors = MixColors( r0, g0, b0, r1, g1, b1 );
				for ( int i = 0; i < 16; i++ )
				{
					int ai = (int)( ( alphaBits >> ( i * 3 ) ) & 7 );
					var col = colors[( bits >> ( i * 2 ) ) & 3];
					SetPixel( rgba, w, h, bx * 4 + ( i % 4 ), by * 4 + ( i / 4 ), ToByte( col.r ), ToByte( col.g ), ToByte( col.b ), alphas[ai] );
				}
			}
	}

	static byte Channel( uint pixel, uint mask )
	{
		if ( mask == 0 ) return 0;
		int shift = 0;
		while ( ( mask & 1u ) == 0 ) { mask >>= 1; shift++; }
		uint v = ( pixel >> shift ) & mask;
		uint max = mask;
		return (byte)( v * 255 / max );
	}

	static void DecodeUncompressed( byte[] data, int offset, int w, int h, uint bitCount, uint mr, uint mg, uint mb, uint ma, byte[] rgba )
	{
		int bytesPerPixel = (int)bitCount / 8;
		if ( bytesPerPixel != 3 && bytesPerPixel != 4 ) throw new NotSupportedException( $"DDS bitcount {bitCount}" );
		for ( int i = 0; i < w * h; i++ )
		{
			int o = offset + i * bytesPerPixel;
			if ( o + bytesPerPixel > data.Length ) return;
			uint pixel = bytesPerPixel == 4 ? BitConverter.ToUInt32( data, o ) : (uint)( data[o] | ( data[o + 1 ] << 8 ) | ( data[o + 2] << 16 ) );
			rgba[i * 4] = Channel( pixel, mr );
			rgba[i * 4 + 1] = Channel( pixel, mg );
			rgba[i * 4 + 2] = Channel( pixel, mb );
			rgba[i * 4 + 3] = ma == 0 ? (byte)255 : Channel( pixel, ma );
		}
	}

	// ---------- PNG (8/16-bit, non-interlaced) ----------

	static DecodedImage PngDecode( byte[] data )
	{
		if ( data.Length < 33 ) throw new InvalidDataException( "PNG too short" );
		int pos = 8;
		int width = 0, height = 0, bitDepth = 8, colorType = 6, interlace = 0;
		byte[] palette = null, trns = null;
		using var idat = new MemoryStream();
		bool sawIend = false;
		while ( pos + 12 <= data.Length )
		{
			uint len = BitConverter.ToUInt32( data.AsSpan( pos, 4 ) );
			if ( BitConverter.IsLittleEndian ) len = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness( len );
			string type = System.Text.Encoding.ASCII.GetString( data, pos + 4, 4 );
			int chunkData = pos + 8;
			if ( chunkData + len > data.Length ) throw new InvalidDataException( "PNG chunk overruns file" );
			switch ( type )
			{
				case "IHDR":
					width = (int)ReadBe32( data, chunkData );
					height = (int)ReadBe32( data, chunkData + 4 );
					bitDepth = data[chunkData + 8];
					colorType = data[chunkData + 9];
					interlace = data[chunkData + 12];
					break;
				case "PLTE": palette = data.AsSpan( chunkData, (int)len ).ToArray(); break;
				case "tRNS": trns = data.AsSpan( chunkData, (int)len ).ToArray(); break;
				case "IDAT": idat.Write( data, chunkData, (int)len ); break;
				case "IEND": sawIend = true; break;
			}
			pos = chunkData + (int)len + 4;
			if ( sawIend ) break;
		}
		if ( width <= 0 || height <= 0 ) throw new InvalidDataException( "PNG missing IHDR" );
		if ( interlace != 0 ) throw new NotSupportedException( "Interlaced PNG" );
		if ( bitDepth != 8 && bitDepth != 16 ) throw new NotSupportedException( $"PNG bitdepth {bitDepth}" );
		if ( colorType == 3 && palette == null ) throw new InvalidDataException( "PNG palette missing" );

		int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException( $"PNG color type {colorType}" ) };
		int bytesPerChannel = bitDepth / 8;
		int bpp = channels * bytesPerChannel; // filter bpp (bytes per pixel rounded up per PNG spec for 8+ depth)
		int rowBytes = width * bpp;
		idat.Position = 0;
		idat.Position = 2; // skip zlib header (see DbpfPackage)
		using var zlib = new DeflateStream( idat, CompressionMode.Decompress );
		using var rawStream = new MemoryStream();
		zlib.CopyTo( rawStream );
		byte[] raw = rawStream.ToArray();
		if ( raw.Length < ( rowBytes + 1 ) * height ) throw new InvalidDataException( "PNG raster truncated" );

		var pixels = new byte[(long)width * height * 4];
		var prevRow = new byte[rowBytes];
		for ( int y = 0; y < height; y++ )
		{
			int rowStart = y * ( rowBytes + 1 );
			int filter = raw[rowStart];
			var row = new byte[rowBytes];
			Array.Copy( raw, rowStart + 1, row, 0, rowBytes );
			UnfilterRow( filter, row, prevRow, bpp );
			ConvertRow( row, y, width, colorType, bytesPerChannel, palette, trns, pixels );
			prevRow = row;
		}
		return new DecodedImage { Width = width, Height = height, Rgba = pixels };
	}

	static uint ReadBe32( byte[] d, int o ) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian( d.AsSpan( o, 4 ) );

	static void UnfilterRow( int filter, byte[] row, byte[] prev, int bpp )
	{
		for ( int i = 0; i < row.Length; i++ )
		{
			int left = i >= bpp ? row[i - bpp] : 0;
			int up = prev[i];
			int upLeft = i >= bpp ? prev[i - bpp] : 0;
			int add = filter switch
			{
				0 => 0,
				1 => left,
				2 => up,
				3 => ( left + up ) / 2,
				4 => Paeth( left, up, upLeft ),
				_ => throw new InvalidDataException( $"PNG filter {filter}" ),
			};
			row[i] = unchecked( (byte)( row[i] + add ) );
		}
	}

	static int Paeth( int a, int b, int c )
	{
		int p = a + b - c;
		int pa = Math.Abs( p - a ), pb = Math.Abs( p - b ), pc = Math.Abs( p - c );
		if ( pa <= pb && pa <= pc ) return a;
		if ( pb <= pc ) return b;
		return c;
	}

	static void ConvertRow( byte[] row, int y, int width, int colorType, int bpc, byte[] palette, byte[] trns, byte[] pixels )
	{
		int Get( int i ) => bpc == 2 ? row[i] : row[i]; // 16-bit: take high byte (first byte, big-endian)
		for ( int x = 0; x < width; x++ )
		{
			int dst = ( y * width + x ) * 4;
			switch ( colorType )
			{
				case 0:
					{
						byte g = (byte)Get( x * bpc );
						pixels[dst] = g; pixels[dst + 1] = g; pixels[dst + 2] = g; pixels[dst + 3] = 255;
						break;
					}
				case 2:
					pixels[dst] = (byte)Get( x * bpc * 3 );
					pixels[dst + 1] = (byte)Get( x * bpc * 3 + bpc );
					pixels[dst + 2] = (byte)Get( x * bpc * 3 + bpc * 2 );
					pixels[dst + 3] = 255;
					break;
				case 3:
					{
						int idx = row[x * bpc];
						int po = idx * 3;
						if ( po + 2 >= palette.Length ) throw new InvalidDataException( "PNG palette index out of range" );
						pixels[dst] = palette[po]; pixels[dst + 1] = palette[po + 1]; pixels[dst + 2] = palette[po + 2];
						pixels[dst + 3] = trns != null && idx < trns.Length ? trns[idx] : (byte)255;
						break;
					}
				case 4:
					{
						byte g = (byte)Get( x * bpc * 2 );
						pixels[dst] = g; pixels[dst + 1] = g; pixels[dst + 2] = g;
						pixels[dst + 3] = (byte)Get( x * bpc * 2 + bpc );
						break;
					}
				case 6:
					for ( int c = 0; c < 4; c++ ) pixels[dst + c] = (byte)Get( x * bpc * 4 + c * bpc );
					break;
			}
		}
	}
}
