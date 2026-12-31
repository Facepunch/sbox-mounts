using System;
using System.Buffers.Binary;
using System.Text;

namespace SithEngine.Sith;

/// <summary>Decoded Sith Engine .MAT material/texture (version 0x32).</summary>
public sealed class MatFile
{
	private const uint MatMagic = 0x2054414D; // "MAT "
	private const uint RequiredRevision = 0x32; // '2'
	private const int HeaderSize = 76; // 20 bytes + 14 * 4 bytes (rdTexFormat)

	public int Width { get; }
	public int Height { get; }
	public int CelCount { get; }
	public bool IsTransparent { get; }
	public bool IsColorOnly { get; }
	public byte[] RgbaData { get; }

	private MatFile( int width, int height, int celCount, bool isTransparent, bool isColorOnly, byte[] rgbaData )
	{
		Width = width;
		Height = height;
		CelCount = celCount;
		IsTransparent = isTransparent;
		IsColorOnly = isColorOnly;
		RgbaData = rgbaData;
	}

	private readonly record struct TexFormat(
		uint ColorMode,
		uint Bpp,
		int RedBits,
		int GreenBits,
		int BlueBits,
		int RedShift,
		int GreenShift,
		int BlueShift,
		int AlphaBits,
		int AlphaShift );

	/// <summary>Fast header-only dimension lookup used by .3DO loaders for texel UV normalization.</summary>
	public static bool TryReadDimensions( ReadOnlySpan<byte> data, out int width, out int height )
	{
		width = 32;
		height = 32;

		if ( data.Length < HeaderSize )
			return false;

		uint magic = BinaryPrimitives.ReadUInt32LittleEndian( data );
		uint revision = BinaryPrimitives.ReadUInt32LittleEndian( data[4..] );
		if ( magic != MatMagic || revision != RequiredRevision )
			return false;

		uint type = BinaryPrimitives.ReadUInt32LittleEndian( data[8..] );
		int numTexinfo = BinaryPrimitives.ReadInt32LittleEndian( data[12..] );
		int numTextures = BinaryPrimitives.ReadInt32LittleEndian( data[16..] );

		if ( type == 0 || numTextures <= 0 )
		{
			width = 32;
			height = 32;
			return true;
		}

		int offset = HeaderSize;
		for ( int i = 0; i < numTexinfo; i++ )
		{
			if ( offset + 24 > data.Length )
				return false;

			uint texType = BinaryPrimitives.ReadUInt32LittleEndian( data[offset..] );
			offset += 24;
			if ( (texType & 8) != 0 )
				offset += 16;
		}

		if ( offset + 24 > data.Length )
			return false;

		int w = BinaryPrimitives.ReadInt32LittleEndian( data[offset..] );
		int h = BinaryPrimitives.ReadInt32LittleEndian( data[(offset + 4)..] );
		if ( w <= 0 || h <= 0 )
			return false;

		width = w;
		height = h;
		return true;
	}

	public static MatFile Parse( byte[] data, CmpPalette fallbackPalette, string name = null )
	{
		ArgumentNullException.ThrowIfNull( data );
		ArgumentNullException.ThrowIfNull( fallbackPalette );

		if ( data.Length < HeaderSize )
			throw new InvalidDataException( $"{name ?? "MAT"}: file too small ({data.Length} bytes)." );

		using var ms = new MemoryStream( data, writable: false );
		using var reader = new BinaryReader( ms, Encoding.ASCII );

		uint magic = reader.ReadUInt32();
		if ( magic != MatMagic )
			throw new InvalidDataException( $"{name ?? "MAT"}: invalid MAT magic 0x{magic:X8}." );

		uint revision = reader.ReadUInt32();
		if ( revision != RequiredRevision )
			throw new InvalidDataException( $"{name ?? "MAT"}: unsupported MAT revision 0x{revision:X}." );

		uint type = reader.ReadUInt32();
		int numTexinfo = reader.ReadInt32();
		int numTextures = reader.ReadInt32();

		uint colorMode = reader.ReadUInt32();
		uint bpp = reader.ReadUInt32();
		int rBits = (int)reader.ReadUInt32();
		int gBits = (int)reader.ReadUInt32();
		int bBits = (int)reader.ReadUInt32();
		int rShift = (int)reader.ReadUInt32();
		int gShift = (int)reader.ReadUInt32();
		int bShift = (int)reader.ReadUInt32();
		_ = reader.ReadUInt32(); // r_bitdiff
		_ = reader.ReadUInt32(); // g_bitdiff
		_ = reader.ReadUInt32(); // b_bitdiff
		int aBits = (int)reader.ReadUInt32();
		int aShift = (int)reader.ReadUInt32();
		_ = reader.ReadUInt32(); // a_bitdiff

		var format = new TexFormat( colorMode, bpp, rBits, gBits, bBits, rShift, gShift, bShift, aBits, aShift );

		if ( numTexinfo < 0 || numTextures < 0 )
			throw new InvalidDataException( $"{name ?? "MAT"}: negative record count." );

		var texinfoColors = new uint[numTexinfo];
		var texinfoTextureIndices = new int[numTexinfo];
		for ( int i = 0; i < numTexinfo; i++ )
		{
			uint texType = reader.ReadUInt32();
			uint solidColor = reader.ReadUInt32();
			reader.BaseStream.Seek( 16, SeekOrigin.Current );

			texinfoColors[i] = solidColor;
			if ( (texType & 8) != 0 )
			{
				_ = reader.ReadUInt32();
				_ = reader.ReadUInt32();
				_ = reader.ReadUInt32();
				texinfoTextureIndices[i] = reader.ReadInt32();
			}
		}

		// Solid-color MATs (type 0 or no texture records) expand to a 4x4 RGBA cel.
		if ( type == 0 || numTextures == 0 )
		{
			const int w = 4;
			const int h = 4;
			int celCount = Math.Max( 1, numTexinfo );
			var rgba = new byte[w * h * 4 * celCount];
			for ( int c = 0; c < celCount; c++ )
			{
				int colorIndex = c < texinfoColors.Length ? (int)texinfoColors[c] : 0;
				fallbackPalette.GetRgb( colorIndex, out byte r, out byte g, out byte b );
				int sliceBase = c * w * h * 4;
				for ( int p = 0; p < w * h; p++ )
				{
					int dst = sliceBase + p * 4;
					rgba[dst] = r;
					rgba[dst + 1] = g;
					rgba[dst + 2] = b;
					rgba[dst + 3] = 255;
				}
			}

			return new MatFile( w, h, celCount, isTransparent: false, isColorOnly: true, rgba );
		}

		int bytesPerPixel = (int)(format.Bpp / 8);
		if ( bytesPerPixel is not (1 or 2 or 3 or 4) )
			throw new InvalidDataException( $"{name ?? "MAT"}: unsupported bpp {format.Bpp}." );

		var rawMips = new List<(int W, int H, bool AlphaEn, uint TransColor, byte[] Pixels)>( numTextures );
		for ( int t = 0; t < numTextures; t++ )
		{
			int w = reader.ReadInt32();
			int h = reader.ReadInt32();
			uint alphaEn = reader.ReadUInt32();
			_ = reader.ReadUInt32(); // unk_0c
			uint transparentColor = reader.ReadUInt32();
			uint numMipmaps = reader.ReadUInt32();

			if ( w <= 0 || h <= 0 || numMipmaps == 0 )
				throw new InvalidDataException( $"{name ?? "MAT"}: invalid texture header {w}x{h}, mips={numMipmaps}." );

			int mip0Size = w * h * bytesPerPixel;
			var mip0Bytes = reader.ReadBytes( mip0Size );
			if ( mip0Bytes.Length != mip0Size )
				throw new EndOfStreamException( $"{name ?? "MAT"}: truncated mip0 data." );

			int mw = w >> 1;
			int mh = h >> 1;
			for ( uint m = 1; m < numMipmaps; m++ )
			{
				long skip = (long)Math.Max( 1, mw ) * Math.Max( 1, mh ) * bytesPerPixel;
				ms.Seek( skip, SeekOrigin.Current );
				mw >>= 1;
				mh >>= 1;
			}

			rawMips.Add( (w, h, (alphaEn & 1) != 0, transparentColor, mip0Bytes) );
		}

		// Some MATs carry an embedded 768-byte palette when (type & 1) != 0.
		CmpPalette palette = fallbackPalette;
		if ( (type & 1) != 0 && ms.Length - ms.Position >= 256 * 3 )
		{
			palette = CmpPalette.FromRgb768( reader.ReadBytes( 256 * 3 ) );
		}

		int baseWidth = rawMips[0].W;
		int baseHeight = rawMips[0].H;
		int sliceBytes = baseWidth * baseHeight * 4;
		int cels = rawMips.Count;
		var output = new byte[sliceBytes * cels];
		bool anyTransparent = false;

		for ( int c = 0; c < cels; c++ )
		{
			var mip = rawMips[c];
			var dst = output.AsSpan( c * sliceBytes, sliceBytes );
			if ( mip.AlphaEn )
				anyTransparent = true;

			if ( mip.W == baseWidth && mip.H == baseHeight )
			{
				DecodePixels( mip.Pixels, dst, mip.W * mip.H, format, palette, mip.AlphaEn, mip.TransColor, ref anyTransparent );
			}
			else
			{
				// Rare fallback if a multi-cel MAT changes frame dimensions: decode into temp and copy top-left overlap.
				var temp = new byte[mip.W * mip.H * 4];
				DecodePixels( mip.Pixels, temp, mip.W * mip.H, format, palette, mip.AlphaEn, mip.TransColor, ref anyTransparent );
				int copyW = Math.Min( baseWidth, mip.W );
				int copyH = Math.Min( baseHeight, mip.H );
				for ( int y = 0; y < copyH; y++ )
					temp.AsSpan( y * mip.W * 4, copyW * 4 ).CopyTo( dst.Slice( y * baseWidth * 4, copyW * 4 ) );
			}
		}

		if ( format.AlphaBits > 0 )
			anyTransparent = true;

		return new MatFile( baseWidth, baseHeight, cels, anyTransparent, isColorOnly: false, output );
	}

	private static void DecodePixels(
		ReadOnlySpan<byte> src,
		Span<byte> dst,
		int pixelCount,
		TexFormat fmt,
		CmpPalette palette,
		bool colorKeyAlpha,
		uint transparentColor,
		ref bool anyTransparent )
	{
		if ( fmt.ColorMode == 0 || fmt.Bpp == 8 )
		{
			byte key = (byte)transparentColor;
			for ( int i = 0; i < pixelCount; i++ )
			{
				byte idx = src[i];
				palette.GetRgb( idx, out byte r, out byte g, out byte b );
				byte a = (colorKeyAlpha && idx == key) ? (byte)0 : (byte)255;
				int o = i * 4;
				dst[o] = r;
				dst[o + 1] = g;
				dst[o + 2] = b;
				dst[o + 3] = a;
			}
			return;
		}

		if ( fmt.Bpp == 16 )
		{
			for ( int i = 0; i < pixelCount; i++ )
			{
				ushort px = BinaryPrimitives.ReadUInt16LittleEndian( src[(i * 2)..] );
				byte r = ExpandChannel( px, fmt.RedShift, fmt.RedBits );
				byte g = ExpandChannel( px, fmt.GreenShift, fmt.GreenBits );
				byte b = ExpandChannel( px, fmt.BlueShift, fmt.BlueBits );
				byte a = fmt.AlphaBits > 0
					? ExpandChannel( px, fmt.AlphaShift, fmt.AlphaBits )
					: (colorKeyAlpha && px == transparentColor ? (byte)0 : (byte)255);

				if ( a < 255 )
					anyTransparent = true;

				int o = i * 4;
				dst[o] = r;
				dst[o + 1] = g;
				dst[o + 2] = b;
				dst[o + 3] = a;
			}
			return;
		}

		if ( fmt.Bpp == 24 )
		{
			for ( int i = 0; i < pixelCount; i++ )
			{
				int s = i * 3;
				uint px = (uint)(src[s] | (src[s + 1] << 8) | (src[s + 2] << 16));
				byte r = ExpandChannel( px, fmt.RedShift, fmt.RedBits );
				byte g = ExpandChannel( px, fmt.GreenShift, fmt.GreenBits );
				byte b = ExpandChannel( px, fmt.BlueShift, fmt.BlueBits );
				byte a = (colorKeyAlpha && px == transparentColor) ? (byte)0 : (byte)255;

				int o = i * 4;
				dst[o] = r;
				dst[o + 1] = g;
				dst[o + 2] = b;
				dst[o + 3] = a;
			}
			return;
		}

		// 32-bit
		for ( int i = 0; i < pixelCount; i++ )
		{
			uint px = BinaryPrimitives.ReadUInt32LittleEndian( src[(i * 4)..] );
			byte r = ExpandChannel( px, fmt.RedShift, fmt.RedBits );
			byte g = ExpandChannel( px, fmt.GreenShift, fmt.GreenBits );
			byte b = ExpandChannel( px, fmt.BlueShift, fmt.BlueBits );
			byte a = fmt.AlphaBits > 0
				? ExpandChannel( px, fmt.AlphaShift, fmt.AlphaBits )
				: (colorKeyAlpha && px == transparentColor ? (byte)0 : (byte)255);

			if ( a < 255 )
				anyTransparent = true;

			int o = i * 4;
			dst[o] = r;
			dst[o + 1] = g;
			dst[o + 2] = b;
			dst[o + 3] = a;
		}
	}

	private static byte ExpandChannel( uint pixel, int shift, int bits )
	{
		if ( bits <= 0 )
			return 0;

		uint mask = (1u << bits) - 1u;
		uint val = (pixel >> shift) & mask;
		if ( bits >= 8 )
			return (byte)(val >> (bits - 8));

		// Replicate high bits into low bits so full intensity maps cleanly to 255.
		return (byte)((val << (8 - bits)) | (val >> Math.Max( 0, 2 * bits - 8 )));
	}
}
