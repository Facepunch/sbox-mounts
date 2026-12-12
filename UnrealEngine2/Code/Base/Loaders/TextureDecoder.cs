using System;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

/// <summary>
/// Decodes the top level of a UE2 texture to plain RGBA (4 bytes a pixel), for loaders that need to change pixels
/// rather than upload them as they are. DXT1/3/5 are the standard BC1/2/3 block formats.
/// </summary>
internal static class TextureDecoder
{
	/// <summary>RGBA pixels for <paramref name="pixels"/>, or null for a format it doesn't handle.</summary>
	public static byte[] ToRgba( TextureFormat format, int width, int height, ReadOnlySpan<byte> pixels )
	{
		var rgba = new byte[checked(width * height * 4)];
		switch ( format )
		{
			case TextureFormat.Rgba8: // Stored BGRA.
				for ( int i = 0; i < width * height; i++ )
				{
					rgba[i * 4] = pixels[i * 4 + 2];
					rgba[i * 4 + 1] = pixels[i * 4 + 1];
					rgba[i * 4 + 2] = pixels[i * 4];
					rgba[i * 4 + 3] = pixels[i * 4 + 3];
				}
				return rgba;
			case TextureFormat.P8: // Already expanded to RGBA by the texture reader.
				pixels[..rgba.Length].CopyTo( rgba );
				return rgba;
			case TextureFormat.Dxt1:
			case TextureFormat.Dxt3:
			case TextureFormat.Dxt5:
				DecodeBlocks( format, width, height, pixels, rgba );
				return rgba;
			default:
				return null;
		}
	}

	static void DecodeBlocks( TextureFormat format, int width, int height, ReadOnlySpan<byte> data, byte[] rgba )
	{
		int blockSize = format == TextureFormat.Dxt1 ? 8 : 16;
		int blocksWide = Math.Max( 1, (width + 3) / 4 ), blocksHigh = Math.Max( 1, (height + 3) / 4 );
		Span<byte> colors = stackalloc byte[16];
		Span<byte> alphas = stackalloc byte[16];
		for ( int by = 0; by < blocksHigh; by++ )
			for ( int bx = 0; bx < blocksWide; bx++ )
			{
				var block = data.Slice( (by * blocksWide + bx) * blockSize, blockSize );
				var colorBlock = blockSize == 16 ? block[8..] : block;
				ReadAlpha( format, block, alphas );
				ReadColors( colorBlock, colors, format == TextureFormat.Dxt1 );
				uint indices = BitConverter.ToUInt32( colorBlock[4..8] );
				for ( int p = 0; p < 16; p++ )
				{
					int x = bx * 4 + (p & 3), y = by * 4 + (p >> 2);
					if ( x >= width || y >= height ) continue;
					int c = (int)((indices >> (p * 2)) & 3);
					int o = (y * width + x) * 4;
					rgba[o] = colors[c * 4];
					rgba[o + 1] = colors[c * 4 + 1];
					rgba[o + 2] = colors[c * 4 + 2];
					rgba[o + 3] = format == TextureFormat.Dxt1 ? colors[c * 4 + 3] : alphas[p];
				}
			}
	}

	// The block's four colours, RGBA. DXT1 blocks whose first endpoint isn't larger have a transparent fourth colour.
	static void ReadColors( ReadOnlySpan<byte> block, Span<byte> colors, bool punchThrough )
	{
		ushort c0 = BitConverter.ToUInt16( block[..2] ), c1 = BitConverter.ToUInt16( block[2..4] );
		Expand( c0, colors[..4] );
		Expand( c1, colors[4..8] );
		bool fourColors = c0 > c1 || !punchThrough;
		for ( int i = 0; i < 3; i++ )
		{
			int a = colors[i], b = colors[4 + i];
			colors[8 + i] = (byte)(fourColors ? (2 * a + b) / 3 : (a + b) / 2);
			colors[12 + i] = (byte)(fourColors ? (a + 2 * b) / 3 : 0);
		}
		colors[11] = 255;
		colors[15] = (byte)(fourColors ? 255 : 0);

		static void Expand( ushort c, Span<byte> rgba )
		{
			rgba[0] = (byte)(((c >> 11) & 31) * 255 / 31);
			rgba[1] = (byte)(((c >> 5) & 63) * 255 / 63);
			rgba[2] = (byte)((c & 31) * 255 / 31);
			rgba[3] = 255;
		}
	}

	static void ReadAlpha( TextureFormat format, ReadOnlySpan<byte> block, Span<byte> alphas )
	{
		if ( format == TextureFormat.Dxt3 )
		{
			for ( int p = 0; p < 16; p++ ) alphas[p] = (byte)(((block[p / 2] >> ((p & 1) * 4)) & 15) * 17);
			return;
		}
		if ( format != TextureFormat.Dxt5 ) return;
		int a0 = block[0], a1 = block[1];
		Span<byte> table = stackalloc byte[8];
		table[0] = (byte)a0;
		table[1] = (byte)a1;
		for ( int i = 1; i < 7; i++ )
			table[1 + i] = (byte)(a0 > a1 ? ((7 - i) * a0 + i * a1) / 7 : i < 5 ? ((5 - i) * a0 + i * a1) / 5 : 0);
		if ( a0 <= a1 ) { table[6] = 0; table[7] = 255; }
		ulong bits = 0;
		for ( int i = 0; i < 6; i++ ) bits |= (ulong)block[2 + i] << (8 * i);
		for ( int p = 0; p < 16; p++ ) alphas[p] = table[(int)((bits >> (p * 3)) & 7)];
	}
}
