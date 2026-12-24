using System;
using System.Collections.Generic;
using System.IO;

namespace BlackOps2.Formats;

public enum PixelFormat { Rgba8, Rgb8, LuminanceAlpha, Luminance, Alpha, Dxt1, Dxt3, Dxt5, Bc5, Rgba16F }

/// <summary>Pixels of a 2D texture's largest level, ready to upload.</summary>
public readonly record struct Pixels( PixelFormat Format, int Width, int Height, byte[] Data )
{
	/// <summary>The same picture at half the size and so on, if the game has those.</summary>
	public Pixels[] Smaller { get; init; } = [];
	public bool IsPacked => Format is PixelFormat.Dxt1 or PixelFormat.Dxt3 or PixelFormat.Dxt5 or PixelFormat.Bc5;
}

/// <summary>Black Ops II image files (IWi version 27). Levels are stored smallest first.</summary>
public static class Iwi
{
	public static Pixels Read( byte[] file )
	{
		if ( file.Length < 64 || file[0] != 'I' || file[1] != 'W' || file[2] != 'i' || file[3] != 27 ) throw new InvalidDataException( "Not a Black Ops II image" );
		var format = file[4] switch
		{
			0x01 => PixelFormat.Rgba8,
			0x02 => PixelFormat.Rgb8,
			0x03 => PixelFormat.LuminanceAlpha,
			0x04 => PixelFormat.Luminance,
			0x05 => PixelFormat.Alpha,
			0x0B => PixelFormat.Dxt1,
			0x0C => PixelFormat.Dxt3,
			0x0D => PixelFormat.Dxt5,
			0x0E => PixelFormat.Bc5,
			0x13 => PixelFormat.Rgba16F,
			var other => throw new InvalidDataException( $"Unknown image format {other:x}" )
		};
		if ( (file[5] & 0x0C) != 0 ) throw new InvalidDataException( "Cube and volume images aren't supported" );

		int width = BitConverter.ToUInt16( file, 6 ), height = BitConverter.ToUInt16( file, 8 );
		int size = Size( format, width, height );
		int end = BitConverter.ToInt32( file, 32 );
		if ( end > file.Length || end - size < 64 ) throw new InvalidDataException( "Image is cut short" );
		int at = end - size;
		return new( format, width, height, file.AsSpan( at, size ).ToArray() ) { Smaller = Levels( format, width, height, step => (at -= step) >= 64 ? file.AsSpan( at, step ).ToArray() : null ) };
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

	/// <summary>The six sides of a sky, one after the other: along x, y and z, forwards first.</summary>
	public static Pixels[] ReadCube( byte[] file )
	{
		if ( file.Length < 64 || file[0] != 'I' || file[1] != 'W' || file[2] != 'i' || file[3] != 27 || (file[5] & 0x0C) != 4 || file[4] is not (0x0B or 0x0D) ) throw new InvalidDataException( "Not a sky" );
		var format = file[4] == 0x0B ? PixelFormat.Dxt1 : PixelFormat.Dxt5;
		int width = BitConverter.ToUInt16( file, 6 ), height = BitConverter.ToUInt16( file, 8 ), size = Size( format, width, height );
		// The largest level comes last
		int first = file.Length - size * 6;
		if ( first < 64 ) throw new InvalidDataException( "Sky is cut short" );
		var sides = new Pixels[6];
		for ( int i = 0; i < 6; i++ ) sides[i] = new( format, width, height, file.AsSpan( first + i * size, size ).ToArray() );
		return sides;
	}

	/// <summary>An image stored in a zone, which starts with its largest level.</summary>
	public static Pixels? FromDxgi( int dxgi, int width, int height, byte[] data )
	{
		PixelFormat? format = dxgi switch
		{
			28 or 29 => PixelFormat.Rgba8,
			61 => PixelFormat.Luminance,
			65 => PixelFormat.Alpha,
			71 or 72 => PixelFormat.Dxt1,
			74 or 75 => PixelFormat.Dxt3,
			77 or 78 => PixelFormat.Dxt5,
			83 => PixelFormat.Bc5,
			_ => null
		};
		if ( format is not { } f ) return null;
		int size = Size( f, width, height );
		if ( size > data.Length ) return null;
		int at = size;
		return new Pixels( f, width, height, data.AsSpan( 0, size ).ToArray() ) { Smaller = Levels( f, width, height, step => (at += step) <= data.Length ? data.AsSpan( at - step, step ).ToArray() : null ) };
	}

	static int Size( PixelFormat format, int width, int height )
	{
		int blocks = Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 );
		return format switch
		{
			PixelFormat.Dxt1 => blocks * 8,
			PixelFormat.Dxt3 or PixelFormat.Dxt5 or PixelFormat.Bc5 => blocks * 16,
			PixelFormat.Rgba16F => width * height * 8,
			PixelFormat.Rgba8 => width * height * 4,
			PixelFormat.Rgb8 => width * height * 3,
			PixelFormat.LuminanceAlpha => width * height * 2,
			_ => width * height
		};
	}
}
