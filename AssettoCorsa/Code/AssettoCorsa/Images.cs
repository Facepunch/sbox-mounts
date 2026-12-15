// DDS/DXT image decoding copied from IdTech3/Code/Formats/Images.cs in this repo
// (PixelFormat, ImageData, Dds and Dxt classes; Tga/Iwi/Bin-Vector3 helpers omitted).
// SPDX-License-Identifier: MIT (Facepunch sbox-mounts repository terms apply)
#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace AssettoCorsa;

/// <summary>Minimal little-endian byte reader over an image buffer (subset of IdTech3's Bin).</summary>
public readonly struct Bin
{
	public readonly byte[] Data;
	public Bin( byte[] data ) { Data = data ?? Array.Empty<byte>(); }

	public bool Has( int offset, int size ) => offset >= 0 && size >= 0 && (long)offset + size <= Data.Length;

	public int I32( int o ) => Has( o, 4 ) ? BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( o, 4 ) ) : 0;
	public uint U32( int o ) => Has( o, 4 ) ? BinaryPrimitives.ReadUInt32LittleEndian( Data.AsSpan( o, 4 ) ) : 0;
	public byte U8( int o ) => o >= 0 && o < Data.Length ? Data[o] : (byte)0;

	public byte[] Slice( int o, int size )
	{
		if ( !Has( o, size ) ) return Array.Empty<byte>();
		var r = new byte[size];
		Buffer.BlockCopy( Data, o, r, 0, size );
		return r;
	}
}

public enum PixelFormat { Rgba8, Dxt1, Dxt3, Dxt5 }

/// <summary>
/// A decoded image. For <see cref="PixelFormat.Rgba8"/> only the top mip is stored.
/// Compressed images keep their mip chain, largest first.
/// </summary>
public sealed class ImageData
{
	public int Width, Height;
	public PixelFormat Format = PixelFormat.Rgba8;
	public List<byte[]> Mips = new();
	public bool HasAlpha;

	public byte[] Pixels => Mips.Count > 0 ? Mips[0] : null;

	public static int MipSize( PixelFormat f, int w, int h )
	{
		w = Math.Max( 1, w ); h = Math.Max( 1, h );
		return f switch
		{
			PixelFormat.Rgba8 => w * h * 4,
			PixelFormat.Dxt1 => Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * 8,
			_ => Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * 16,
		};
	}

	/// <summary>Full chain down to 1x1 present?</summary>
	public bool HasFullMipChain
	{
		get
		{
			int levels = 1, w = Width, h = Height;
			while ( w > 1 || h > 1 ) { w = Math.Max( 1, w / 2 ); h = Math.Max( 1, h / 2 ); levels++; }
			return Mips.Count >= levels;
		}
	}

	/// <summary>Convert to RGBA8 (top mip only).</summary>
	public ImageData ToRgba()
	{
		if ( Format == PixelFormat.Rgba8 ) return this;
		var rgba = Dxt.Decode( Format, Mips[0], Width, Height );
		return new ImageData { Width = Width, Height = Height, Format = PixelFormat.Rgba8, Mips = { rgba }, HasAlpha = HasAlpha };
	}

	public static bool DetectAlpha( byte[] rgba )
	{
		for ( int i = 3; i < rgba.Length; i += 4 )
			if ( rgba[i] != 255 ) return true;
		return false;
	}
}

public static class Dds
{
	public static ImageData Decode( byte[] data )
	{
		var b = new Bin( data );
		if ( data is null || data.Length < 128 || b.U32( 0 ) != 0x20534444 ) return null; // "DDS "

		int height = b.I32( 12 );
		int width = b.I32( 16 );
		int mipCount = Math.Max( 1, b.I32( 28 ) );
		int pfFlags = b.I32( 80 );
		uint fourCC = b.U32( 84 );
		int rgbBits = b.I32( 88 );
		uint rMask = b.U32( 92 ), gMask = b.U32( 96 ), bMask = b.U32( 100 ), aMask = b.U32( 104 );
		int caps2 = b.I32( 112 );
		if ( width <= 0 || height <= 0 ) return null;
		if ( (caps2 & 0x200) != 0 ) return null; // cubemaps not handled here

		int offset = 128;
		var img = new ImageData { Width = width, Height = height };

		if ( (pfFlags & 0x4) != 0 )
		{
			img.Format = fourCC switch
			{
				0x31545844 => PixelFormat.Dxt1, // DXT1
				0x32545844 or 0x33545844 => PixelFormat.Dxt3, // DXT2/3
				0x34545844 or 0x35545844 => PixelFormat.Dxt5, // DXT4/5
				_ => (PixelFormat)(-1),
			};
			if ( (int)img.Format < 0 ) return null;

			int w = width, h = height;
			for ( int i = 0; i < mipCount; i++ )
			{
				int size = ImageData.MipSize( img.Format, w, h );
				if ( !b.Has( offset, size ) ) break;
				img.Mips.Add( b.Slice( offset, size ) );
				offset += size;
				w = Math.Max( 1, w / 2 ); h = Math.Max( 1, h / 2 );
			}
			if ( img.Mips.Count == 0 ) return null;
			img.HasAlpha = img.Format != PixelFormat.Dxt1 || Dxt1HasAlpha( img.Mips[0] );
			return img;
		}

		// uncompressed: decode every mip level (packed rows) so the true chain uploads
		int bytes = rgbBits / 8;
		if ( bytes < 1 || bytes > 4 ) return null;
		bool alpha = (pfFlags & 0x1) != 0 && aMask != 0;
		bool lum = (pfFlags & 0x20000) != 0;
		int lvlW = width, lvlH = height, lvlOffset = offset;
		for ( int level = 0; level < mipCount; level++ )
		{
			var levelSize = lvlW * lvlH * bytes;
			if ( !b.Has( lvlOffset, levelSize ) ) break;
			var outp = new byte[lvlW * lvlH * 4];
			var count = lvlW * lvlH;
			for ( int i = 0; i < count; i++ )
			{
				int p = lvlOffset + i * bytes;
				uint v = 0;
				for ( int k = 0; k < bytes; k++ ) v |= (uint)data[p + k] << (8 * k);
				if ( lum )
				{
					byte l = (byte)Extract( v, rMask == 0 ? 0xff : rMask );
					outp[i * 4] = outp[i * 4 + 1] = outp[i * 4 + 2] = l;
				}
				else
				{
					outp[i * 4] = (byte)Extract( v, rMask );
					outp[i * 4 + 1] = (byte)Extract( v, gMask );
					outp[i * 4 + 2] = (byte)Extract( v, bMask );
				}
				outp[i * 4 + 3] = alpha ? (byte)Extract( v, aMask ) : (byte)255;
			}
			img.Mips.Add( outp );
			lvlOffset += levelSize;
			lvlW = Math.Max( 1, lvlW / 2 ); lvlH = Math.Max( 1, lvlH / 2 );
		}
		if ( img.Mips.Count == 0 ) return null;
		img.Format = PixelFormat.Rgba8;
		img.HasAlpha = alpha && ImageData.DetectAlpha( img.Mips[0] );
		return img;
	}

	static uint Extract( uint v, uint mask )
	{
		if ( mask == 0 ) return 0;
		int shift = 0;
		while ( ((mask >> shift) & 1) == 0 ) shift++;
		uint m = mask >> shift;
		uint x = (v & mask) >> shift;
		return m == 255 ? x : (uint)(x * 255 / m);
	}

	static bool Dxt1HasAlpha( byte[] blocks )
	{
		for ( int i = 0; i + 8 <= blocks.Length; i += 8 )
		{
			int c0 = blocks[i] | (blocks[i + 1] << 8);
			int c1 = blocks[i + 2] | (blocks[i + 3] << 8);
			if ( c0 > c1 ) continue;
			uint bits = (uint)(blocks[i + 4] | (blocks[i + 5] << 8) | (blocks[i + 6] << 16) | (blocks[i + 7] << 24));
			for ( int k = 0; k < 16; k++ )
				if ( ((bits >> (k * 2)) & 3) == 3 ) return true;
		}
		return false;
	}
}

public static class Dxt
{
	public static byte[] Decode( PixelFormat format, byte[] blocks, int width, int height )
	{
		var outp = new byte[width * height * 4];
		int bw = Math.Max( 1, (width + 3) / 4 ), bh = Math.Max( 1, (height + 3) / 4 );
		int blockSize = format == PixelFormat.Dxt1 ? 8 : 16;
		var colors = new byte[16];
		var alpha = new byte[16];
		var pr = new int[4]; var pg = new int[4]; var pb = new int[4]; var pa = new int[4];

		for ( int by = 0; by < bh; by++ )
			for ( int bx = 0; bx < bw; bx++ )
			{
				int o = (by * bw + bx) * blockSize;
				if ( o + blockSize > blocks.Length ) return outp;

				int colorOffset = o;
				if ( format == PixelFormat.Dxt3 )
				{
					for ( int i = 0; i < 16; i++ )
					{
						int v = (blocks[o + i / 2] >> ((i & 1) * 4)) & 0xf;
						alpha[i] = (byte)(v * 17);
					}
					colorOffset = o + 8;
				}
				else if ( format == PixelFormat.Dxt5 )
				{
					int a0 = blocks[o], a1 = blocks[o + 1];
					ulong bits = 0;
					for ( int i = 0; i < 6; i++ ) bits |= (ulong)blocks[o + 2 + i] << (8 * i);
					for ( int i = 0; i < 16; i++ )
					{
						int code = (int)((bits >> (3 * i)) & 7);
						int a;
						if ( code == 0 ) a = a0;
						else if ( code == 1 ) a = a1;
						else if ( a0 > a1 ) a = ((8 - code) * a0 + (code - 1) * a1) / 7;
						else if ( code == 6 ) a = 0;
						else if ( code == 7 ) a = 255;
						else a = ((6 - code) * a0 + (code - 1) * a1) / 5;
						alpha[i] = (byte)a;
					}
					colorOffset = o + 8;
				}

				int c0 = blocks[colorOffset] | (blocks[colorOffset + 1] << 8);
				int c1 = blocks[colorOffset + 2] | (blocks[colorOffset + 3] << 8);
				Unpack565( c0, out pr[0], out pg[0], out pb[0] );
				Unpack565( c1, out pr[1], out pg[1], out pb[1] );
				pa[0] = pa[1] = pa[2] = pa[3] = 255;
				if ( c0 > c1 || format != PixelFormat.Dxt1 )
				{
					pr[2] = (2 * pr[0] + pr[1]) / 3; pg[2] = (2 * pg[0] + pg[1]) / 3; pb[2] = (2 * pb[0] + pb[1]) / 3;
					pr[3] = (pr[0] + 2 * pr[1]) / 3; pg[3] = (pg[0] + 2 * pg[1]) / 3; pb[3] = (pb[0] + 2 * pb[1]) / 3;
				}
				else
				{
					pr[2] = (pr[0] + pr[1]) / 2; pg[2] = (pg[0] + pg[1]) / 2; pb[2] = (pb[0] + pb[1]) / 2;
					pr[3] = pg[3] = pb[3] = 0; pa[3] = 0;
				}

				uint idx = (uint)(blocks[colorOffset + 4] | (blocks[colorOffset + 5] << 8) | (blocks[colorOffset + 6] << 16) | (blocks[colorOffset + 7] << 24));
				for ( int i = 0; i < 16; i++ )
				{
					int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2);
					if ( x >= width || y >= height ) continue;
					int c = (int)((idx >> (2 * i)) & 3);
					int d = (y * width + x) * 4;
					outp[d] = (byte)pr[c]; outp[d + 1] = (byte)pg[c]; outp[d + 2] = (byte)pb[c];
					outp[d + 3] = format == PixelFormat.Dxt1 ? (byte)pa[c] : alpha[i];
				}
			}
		return outp;
	}

	static void Unpack565( int c, out int r, out int g, out int b )
	{
		r = ((c >> 11) & 31) * 255 / 31;
		g = ((c >> 5) & 63) * 255 / 63;
		b = (c & 31) * 255 / 31;
	}
}
