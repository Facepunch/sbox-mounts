using System;
using System.Collections.Generic;
using System.IO;

namespace ModernWarfareTwo.Formats;

public enum PixelFormat { Rgba8, Rgb8, LuminanceAlpha, Luminance, Alpha, Dxt1, Dxt3, Dxt5, Bc5 }

/// <summary>Pixels of a 2D texture's largest level, ready to upload.</summary>
public readonly record struct Pixels( PixelFormat Format, int Width, int Height, byte[] Data )
{
	/// <summary>The same picture at half the size and so on, if the game has those.</summary>
	public Pixels[] Smaller { get; init; } = [];
	public bool IsPacked => Format is PixelFormat.Dxt1 or PixelFormat.Dxt3 or PixelFormat.Dxt5 or PixelFormat.Bc5;
}

/// <summary>Modern Warfare 2 image files (IWi version 8). Levels are stored smallest first.</summary>
public static class Iwi
{
	const int Header = 32, Version = 8;
	const int Single = 2, Cube = 0x10000, Volume = 0x20000;

	public static Pixels Read( byte[] file )
	{
		var (format, flags, width, height) = ReadHeader( file );
		if ( (flags & (Cube | Volume)) != 0 ) throw new InvalidDataException( "Cube and volume images aren't supported" );

		int at = file.Length - Size( format, width, height );
		if ( at < Header ) throw new InvalidDataException( "Image is cut short" );
		return new( format, width, height, Cut( file, format, at, Size( format, width, height ) ) )
		{
			Smaller = (flags & Single) != 0 ? [] : Levels( format, width, height, step => (at -= step) >= Header ? Cut( file, format, at, step ) : null )
		};
	}

	/// <summary>The six sides of a sky, one after the other: along x, y and z, forwards first.</summary>
	public static Pixels[] ReadCube( byte[] file )
	{
		var (format, flags, width, height) = ReadHeader( file );
		int size = Size( format, width, height ), first = file.Length - size * 6;
		if ( (flags & Cube) == 0 || first < Header ) throw new InvalidDataException( "Not a sky" );
		var sides = new Pixels[6];
		for ( int i = 0; i < 6; i++ ) sides[i] = new( format, width, height, Cut( file, format, first + i * size, size ) );
		return sides;
	}

	static (PixelFormat Format, int Flags, int Width, int Height) ReadHeader( byte[] file )
	{
		if ( file.Length < Header || file[0] != 'I' || file[1] != 'W' || file[2] != 'i' || file[3] != Version ) throw new InvalidDataException( "Not a Modern Warfare 2 image" );
		var format = file[8] switch
		{
			0x01 => PixelFormat.Rgba8,
			0x02 => PixelFormat.Rgb8,
			0x03 => PixelFormat.LuminanceAlpha,
			0x04 => PixelFormat.Luminance,
			0x05 => PixelFormat.Alpha,
			0x0B => PixelFormat.Dxt1,
			0x0C => PixelFormat.Dxt3,
			0x0D => PixelFormat.Dxt5,
			// A few smooth pictures are packed as wavelets
			var other => throw new InvalidDataException( $"Unknown image format {other:x}" )
		};
		return (format, BitConverter.ToInt32( file, 4 ), BitConverter.ToUInt16( file, 10 ), BitConverter.ToUInt16( file, 12 ));
	}

	/// <summary>One level. Plain colours are stored with blue first.</summary>
	static byte[] Cut( byte[] file, PixelFormat format, int at, int size )
	{
		var data = file.AsSpan( at, size ).ToArray();
		int step = format switch { PixelFormat.Rgba8 => 4, PixelFormat.Rgb8 => 3, _ => 0 };
		if ( step > 0 )
			for ( int i = 0; i + 2 < data.Length; i += step ) (data[i], data[i + 2]) = (data[i + 2], data[i]);
		return data;
	}

	/// <summary>The levels under the first.</summary>
	static Pixels[] Levels( PixelFormat format, int width, int height, Func<int, byte[]> read )
	{
		var all = new List<Pixels>();
		while ( width > 1 || height > 1 )
		{
			(width, height) = (Math.Max( 1, width / 2 ), Math.Max( 1, height / 2 ));
			if ( read( Size( format, width, height ) ) is not { } data ) break;
			all.Add( new( format, width, height, data ) );
		}
		return all.ToArray();
	}

	/// <summary>An image stored in a zone, which starts with its largest level.</summary>
	public static Pixels? FromZone( ZoneImage image )
	{
		PixelFormat? format = image.Format switch
		{
			21 or 22 => PixelFormat.Rgba8,
			20 => PixelFormat.Rgb8,
			28 => PixelFormat.Alpha,
			50 => PixelFormat.Luminance,
			51 => PixelFormat.LuminanceAlpha,
			0x31545844 => PixelFormat.Dxt1,
			0x33545844 => PixelFormat.Dxt3,
			0x35545844 => PixelFormat.Dxt5,
			_ => null
		};
		if ( format is not { } f || Size( f, image.Width, image.Height ) is var size && size > image.Embedded.Length ) return null;
		return new Pixels( f, image.Width, image.Height, Cut( image.Embedded, f, 0, size ) );
	}

	static int Size( PixelFormat format, int width, int height )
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
}
