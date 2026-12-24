using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// The game's textures: raw PowerVR texture memory (texDC*.bin) with no headers. Each one is described by an entry of
/// the executable's texture tables (<see cref="GameExe"/>): width, height, a PVR format word (pixel format in the low
/// byte, data layout in the next) and its address in the loaded file.
/// </summary>
static class Pvr
{
	/// <summary>Twiddled (Morton) index: y's bits on the even positions, x's on the odd ones.</summary>
	static int Twiddle( int x, int y )
	{
		int r = 0;
		for ( int i = 0; i < 11; i++ ) r |= ((y >> i) & 1) << (2 * i) | ((x >> i) & 1) << (2 * i + 1);
		return r;
	}

	/// <summary>
	/// A twiddled rectangle is a row (or column) of twiddled squares of the shorter side.
	/// </summary>
	static int TwiddleRect( int x, int y, int w, int h )
	{
		int s = Math.Min( w, h );
		return ((x / s) + (y / s)) * s * s + Twiddle( x % s, y % s );
	}

	static void Pixel( ushort v, int pixelFormat, Span<byte> o )
	{
		switch ( pixelFormat )
		{
			case 0: // ARGB1555
				o[0] = (byte)(((v >> 10) & 31) * 255 / 31); o[1] = (byte)(((v >> 5) & 31) * 255 / 31); o[2] = (byte)((v & 31) * 255 / 31);
				o[3] = (byte)((v & 0x8000) != 0 ? 255 : 0);
				break;
			case 1: // RGB565
				o[0] = (byte)(((v >> 11) & 31) * 255 / 31); o[1] = (byte)(((v >> 5) & 63) * 255 / 63); o[2] = (byte)((v & 31) * 255 / 31);
				o[3] = 255;
				break;
			case 2: // ARGB4444
				o[0] = (byte)(((v >> 8) & 15) * 17); o[1] = (byte)(((v >> 4) & 15) * 17); o[2] = (byte)((v & 15) * 17);
				o[3] = (byte)(((v >> 12) & 15) * 17);
				break;
			default:
				throw new InvalidDataException( $"PVR pixel format {pixelFormat} is not decoded" );
		}
	}

	/// <summary>
	/// Bytes before the top level of a mip-mapped 16-bit twiddled texture: 2 pad bytes, then the levels from 1x1 up
	/// (matched texel for texel against the GameCube copies; 6 pad bytes put every texel two places off).
	/// </summary>
	static int MipSkip16( int w )
	{
		if ( w <= 1 ) return 0;
		int s = 2;
		for ( int n = 1; n < w; n *= 2 ) s += n * n * 2;
		return s;
	}

	/// <summary>Index bytes before the top level of a mip-mapped VQ texture (one byte for 1x1, then n*n/4).</summary>
	static int MipSkipVq( int w )
	{
		int s = 0;
		for ( int n = 1; n < w; n *= 2 ) s += Math.Max( n * n / 4, 1 );
		return s;
	}

	/// <summary>Bytes the texture occupies, or -1 for layouts not decoded.</summary>
	public static int Size( int w, int h, uint format ) => (format >> 8 & 0xff) switch
	{
		1 or 0xd => w * h * 2,
		2 => MipSkip16( w ) + w * h * 2,
		3 => 2048 + w * h / 4,
		4 => 2048 + MipSkipVq( w ) + w * h / 4,
		_ => -1,
	};

	/// <summary>The top level as RGBA8888, rows from the top (the game's v = 0).</summary>
	public static byte[] Decode( ReadOnlySpan<byte> data, int offset, int w, int h, uint format )
	{
		int pixelFormat = (int)(format & 0xff), layout = (int)(format >> 8 & 0xff);
		int size = Size( w, h, format );
		if ( size < 0 ) throw new InvalidDataException( $"PVR data layout 0x{layout:X} is not decoded" );
		if ( offset < 0 || offset + size > data.Length ) throw new InvalidDataException( $"Texture at 0x{offset:X} ({w}x{h}) runs past the file" );
		var rgba = new byte[w * h * 4];
		switch ( layout )
		{
			case 1:
			case 2:
			case 0xd:
				{
					int o = offset + (layout == 2 ? MipSkip16( w ) : 0);
					for ( int y = 0; y < h; y++ )
						for ( int x = 0; x < w; x++ )
							Pixel( BinaryPrimitives.ReadUInt16LittleEndian( data[(o + 2 * TwiddleRect( x, y, w, h ))..] ), pixelFormat, rgba.AsSpan( (y * w + x) * 4, 4 ) );
					break;
				}
			case 3:
			case 4:
				{
					// 256 codebook entries of 2x2 texels (in twiddled order), then one index byte per 2x2 block, twiddled
					int o = offset + 2048 + (layout == 4 ? MipSkipVq( w ) : 0);
					int hw = w / 2, hh = h / 2;
					for ( int y = 0; y < hh; y++ )
						for ( int x = 0; x < hw; x++ )
						{
							int entry = offset + 8 * data[o + TwiddleRect( x, y, hw, hh )];
							for ( int t = 0; t < 4; t++ )
							{
								int px = 2 * x + (t >> 1), py = 2 * y + (t & 1);
								Pixel( BinaryPrimitives.ReadUInt16LittleEndian( data[(entry + 2 * t)..] ), pixelFormat, rgba.AsSpan( (py * w + px) * 4, 4 ) );
							}
						}
					break;
				}
		}
		return rgba;
	}
}
