using System;
using System.IO;

namespace ModernWarfareTwo.Formats;

/// <summary>Expands the game's texture formats to 8 bit RGBA so they can be repacked and given mips.</summary>
public static class TextureDecoder
{
	public static byte[] ToRgba( Pixels p )
	{
		var output = new byte[p.Width * p.Height * 4];
		if ( p.Format is PixelFormat.Dxt1 or PixelFormat.Dxt3 or PixelFormat.Dxt5 or PixelFormat.Bc5 )
		{
			int size = p.Format == PixelFormat.Dxt1 ? 8 : 16, at = 0;
			Span<byte> block = stackalloc byte[64];
			for ( int by = 0; by < p.Height; by += 4 )
				for ( int bx = 0; bx < p.Width; bx += 4, at += size )
				{
					Block( p.Format, p.Data.AsSpan( at, size ), block );
					int wide = Math.Min( 4, p.Width - bx ), high = Math.Min( 4, p.Height - by );
					for ( int y = 0; y < high; y++ )
						block.Slice( y * 16, wide * 4 ).CopyTo( output.AsSpan( ((by + y) * p.Width + bx) * 4 ) );
				}
			return output;
		}

		int pixels = p.Width * p.Height;
		for ( int i = 0; i < pixels; i++ )
		{
			var (r, g, b, a) = p.Format switch
			{
				PixelFormat.Rgba8 => (p.Data[i * 4], p.Data[i * 4 + 1], p.Data[i * 4 + 2], p.Data[i * 4 + 3]),
				PixelFormat.Rgb8 => (p.Data[i * 3], p.Data[i * 3 + 1], p.Data[i * 3 + 2], (byte)255),
				PixelFormat.LuminanceAlpha => (p.Data[i * 2], p.Data[i * 2], p.Data[i * 2], p.Data[i * 2 + 1]),
				PixelFormat.Luminance => (p.Data[i], p.Data[i], p.Data[i], (byte)255),
				PixelFormat.Alpha => ((byte)255, (byte)255, (byte)255, p.Data[i]),
				_ => throw new InvalidDataException( $"{p.Format} textures aren't supported" )
			};
			output[i * 4] = r;
			output[i * 4 + 1] = g;
			output[i * 4 + 2] = b;
			output[i * 4 + 3] = a;
		}
		return output;
	}

	static void Block( PixelFormat format, ReadOnlySpan<byte> data, Span<byte> output )
	{
		if ( format == PixelFormat.Bc5 )
		{
			output.Fill( 255 );
			Channel( data, output, 0 );
			Channel( data[8..], output, 1 );
			return;
		}

		Colors( format == PixelFormat.Dxt1 ? data : data[8..], output, format == PixelFormat.Dxt1 );
		if ( format == PixelFormat.Dxt5 ) Channel( data, output, 3 );
		else if ( format == PixelFormat.Dxt3 )
			for ( int i = 0; i < 16; i++ ) output[i * 4 + 3] = (byte)((data[i / 2] >> (i % 2 * 4) & 15) * 17);
	}

	static void Colors( ReadOnlySpan<byte> data, Span<byte> output, bool cutout )
	{
		int a = data[0] | data[1] << 8, b = data[2] | data[3] << 8;
		Span<byte> palette = stackalloc byte[16];
		palette.Fill( 255 );
		for ( int c = 0; c < 3; c++ )
		{
			int x = Expand( a, c ), y = Expand( b, c );
			palette[c] = (byte)x;
			palette[4 + c] = (byte)y;
			bool four = !cutout || a > b;
			palette[8 + c] = (byte)(four ? (2 * x + y) / 3 : (x + y) / 2);
			palette[12 + c] = (byte)(four ? (x + 2 * y) / 3 : 0);
			if ( !four ) palette[15] = 0;
		}
		uint bits = BitConverter.ToUInt32( data[4..] );
		for ( int i = 0; i < 16; i++, bits >>= 2 ) palette.Slice( (int)(bits & 3) * 4, 4 ).CopyTo( output[(i * 4)..] );
	}

	static int Expand( int color, int channel ) => channel switch
	{
		0 => (color >> 11 & 31) * 255 / 31,
		1 => (color >> 5 & 63) * 255 / 63,
		_ => (color & 31) * 255 / 31
	};

	static void Channel( ReadOnlySpan<byte> data, Span<byte> output, int channel )
	{
		int a = data[0], b = data[1];
		ulong bits = BitConverter.ToUInt64( data ) >> 16;
		for ( int i = 0; i < 16; i++, bits >>= 3 )
		{
			int step = (int)(bits & 7);
			output[i * 4 + channel] = (byte)(step switch
			{
				0 => a,
				1 => b,
				_ when a > b => ((8 - step) * a + (step - 1) * b) / 7,
				6 => 0,
				7 => 255,
				_ => ((6 - step) * a + (step - 1) * b) / 5
			});
		}
	}
}
