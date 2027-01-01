using System;
using System.Collections.Generic;
using System.IO;

namespace IWEngine.Formats;

/// <summary>The engine's pictures (IWi, version 5 of Call of Duty 2, version 6 of Call of Duty 4 and version 8 of Modern Warfare 2). Smaller versions come before the picture itself.</summary>
public static class Iwi
{
	const int Oldest = 5, Newer = 6, Newest = 8;
	const int Single = 2, Cube = 4, Volume = 8;

	public static Pixels Read( byte[] file )
	{
		var (head, format, flags, width, height) = ReadHeader( file );
		if ( (flags & (Cube | Volume)) != 0 ) throw new InvalidDataException( "The sides of a sky or something solid instead of a picture" );
		int at = file.Length;
		var all = new List<Pixels>();
		while ( true )
		{
			int size = Pixels.SizeOf( format, width, height );
			if ( (at -= size) < head ) break;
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
		var (head, format, flags, width, height) = ReadHeader( file );
		int size = Pixels.SizeOf( format, width, height ), first = file.Length - size * 6;
		if ( (flags & Cube) == 0 || first < head ) throw new InvalidDataException( "Not a sky" );
		var sides = new Pixels[6];
		for ( int i = 0; i < 6; i++ ) sides[i] = new( format, width, height, Cut( file, format, first + i * size, size ) );
		return sides;
	}

	/// <summary>The newest ones have more to tell in front, and other numbers for what isn't flat.</summary>
	static (int Head, PixelFormat Format, int Flags, int Width, int Height) ReadHeader( byte[] file )
	{
		if ( file.Length < 32 || file[0] != 'I' || file[1] != 'W' || file[2] != 'i' || file[3] is not (Oldest or Newer or Newest) ) throw new InvalidDataException( "Not one of the game's pictures" );
		bool newest = file[3] == Newest;
		var format = file[newest ? 8 : 4] switch
		{
			0x01 => PixelFormat.Rgba8,
			0x02 => PixelFormat.Rgb8,
			0x03 => PixelFormat.LuminanceAlpha,
			0x04 => PixelFormat.Luminance,
			0x05 => PixelFormat.Alpha,
			0x0B => PixelFormat.Dxt1,
			0x0C => PixelFormat.Dxt3,
			0x0D => PixelFormat.Dxt5,
			// A few are packed as waves
			var other => throw new InvalidDataException( $"An unknown kind of picture, {other:x}" )
		};
		if ( !newest ) return (28, format, file[5], BitConverter.ToUInt16( file, 6 ), BitConverter.ToUInt16( file, 8 ));
		int all = BitConverter.ToInt32( file, 4 );
		return (32, format, all & Single | ((all & 0x10000) != 0 ? Cube : 0) | ((all & 0x20000) != 0 ? Volume : 0), BitConverter.ToUInt16( file, 10 ), BitConverter.ToUInt16( file, 12 ));
	}

	/// <summary>One level. Plain colours have blue first.</summary>
	public static byte[] Cut( byte[] file, PixelFormat format, int at, int size )
	{
		var data = file.AsSpan( at, size ).ToArray();
		int step = format switch { PixelFormat.Rgba8 => 4, PixelFormat.Rgb8 => 3, _ => 0 };
		if ( step > 0 )
			for ( int i = 0; i + 2 < data.Length; i += step ) (data[i], data[i + 2]) = (data[i + 2], data[i]);
		return data;
	}
}
