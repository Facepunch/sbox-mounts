using System;
using System.IO;

namespace IWEngine.Formats;

public enum PixelFormat { Rgba8, Rgb8, LuminanceAlpha, Luminance, Alpha, Dxt1, Dxt3, Dxt5, Bc5 }

/// <summary>A picture the way the game has it.</summary>
public readonly record struct Pixels( PixelFormat Format, int Width, int Height, byte[] Data )
{
	/// <summary>The same picture, each half as large as the one before.</summary>
	public Pixels[] Smaller { get; init; } = [];
	public bool IsPacked => Format is PixelFormat.Dxt1 or PixelFormat.Dxt3 or PixelFormat.Dxt5 or PixelFormat.Bc5;

	public static int SizeOf( PixelFormat format, int width, int height )
	{
		int blocks = Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 );
		return format switch
		{
			PixelFormat.Dxt1 => blocks * 8,
			PixelFormat.Dxt3 or PixelFormat.Dxt5 or PixelFormat.Bc5 => blocks * 16,
			PixelFormat.Rgba8 => width * height * 4,
			PixelFormat.Rgb8 => width * height * 3,
			PixelFormat.LuminanceAlpha => width * height * 2,
			_ => width * height
		};
	}

	/// <summary>Read a .tga file, as red, green, blue and alpha.</summary>
	public static Pixels ReadTga( byte[] file )
	{
		var reader = new ByteReader( file );
		int id = reader.U8(), palette = reader.U8(), kind = reader.U8();
		reader.Take( 9 );
		int width = reader.U16(), height = reader.U16(), depth = reader.U8(), flags = reader.U8();
		reader.Take( id );
		bool packed = kind is 10 or 11, gray = kind is 3 or 11;
		if ( palette != 0 || !(gray ? depth == 8 : kind is 2 or 10 && depth is 24 or 32) ) throw new InvalidDataException( "A kind of TGA file that the game doesn't use" );

		int step = depth / 8;
		var data = new byte[width * height * 4];
		Span<byte> pixel = stackalloc byte[4];
		int run = 0;
		bool repeats = false, fresh = false;
		for ( int i = 0; i < width * height; i++ )
		{
			if ( packed && run == 0 )
			{
				int head = reader.U8();
				(run, repeats, fresh) = ((head & 127) + 1, head > 127, true);
			}
			if ( !packed || !repeats || fresh ) reader.Take( step ).CopyTo( pixel );
			fresh = false;
			run--;
			int row = i / width, at = ((flags & 32) != 0 ? row : height - 1 - row) * width + i % width;
			data[at * 4] = pixel[gray ? 0 : 2];
			data[at * 4 + 1] = pixel[gray ? 0 : 1];
			data[at * 4 + 2] = pixel[0];
			data[at * 4 + 3] = step == 4 ? pixel[3] : (byte)255;
		}
		return new( PixelFormat.Rgba8, width, height, data );
	}
}
