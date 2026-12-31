using System;
using System.Collections.Generic;
using System.IO;

namespace CallOfDuty2.Formats;

/// <summary>The game's pictures (IWi version 5). Smaller versions come before the picture itself.</summary>
public static class Iwi
{
	const int Header = 28, Version = 5;
	const int Single = 2, Cube = 4;

	public static Pixels Read( byte[] file )
	{
		var (format, flags, width, height) = ReadHeader( file );
		if ( (flags & Cube) != 0 ) throw new InvalidDataException( "The sides of a sky instead of a picture" );
		int at = file.Length;
		var all = new List<Pixels>();
		while ( true )
		{
			int size = Pixels.SizeOf( format, width, height );
			if ( (at -= size) < Header ) break;
			all.Add( new( format, width, height, Cut( file, format, at, size ) ) );
			if ( (flags & Single) != 0 || width == 1 && height == 1 ) break;
			(width, height) = (Math.Max( 1, width / 2 ), Math.Max( 1, height / 2 ));
		}
		if ( all.Count == 0 ) throw new InvalidDataException( "The file ends too early" );
		return all[0] with { Smaller = all.GetRange( 1, all.Count - 1 ).ToArray() };
	}

	/// <summary>The six sides of a sky, one after the other: along x, y and z, forwards first.</summary>
	public static Pixels[] ReadCube( byte[] file )
	{
		var (format, flags, width, height) = ReadHeader( file );
		int size = Pixels.SizeOf( format, width, height ), first = file.Length - size * 6;
		if ( (flags & Cube) == 0 || first < Header ) throw new InvalidDataException( "Not a sky" );
		var sides = new Pixels[6];
		for ( int i = 0; i < 6; i++ ) sides[i] = new( format, width, height, Cut( file, format, first + i * size, size ) );
		return sides;
	}

	static (PixelFormat Format, int Flags, int Width, int Height) ReadHeader( byte[] file )
	{
		if ( file.Length < Header || file[0] != 'I' || file[1] != 'W' || file[2] != 'i' || file[3] != Version ) throw new InvalidDataException( "Not one of the game's pictures" );
		var format = file[4] switch
		{
			0x01 => PixelFormat.Rgba8,
			0x02 => PixelFormat.Rgb8,
			0x03 => PixelFormat.LuminanceAlpha,
			0x04 => PixelFormat.Luminance,
			0x0B => PixelFormat.Dxt1,
			0x0C => PixelFormat.Dxt3,
			0x0D => PixelFormat.Dxt5,
			// A few are packed as waves
			var other => throw new InvalidDataException( $"An unknown kind of picture, {other:x}" )
		};
		return (format, file[5], BitConverter.ToUInt16( file, 6 ), BitConverter.ToUInt16( file, 8 ));
	}

	/// <summary>One level. Plain colours have blue first.</summary>
	static byte[] Cut( byte[] file, PixelFormat format, int at, int size )
	{
		var data = file.AsSpan( at, size ).ToArray();
		int step = format switch { PixelFormat.Rgba8 => 4, PixelFormat.Rgb8 => 3, _ => 0 };
		if ( step > 0 )
			for ( int i = 0; i + 2 < data.Length; i += step ) (data[i], data[i + 2]) = (data[i + 2], data[i]);
		return data;
	}
}
