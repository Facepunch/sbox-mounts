using System;
using System.IO;

namespace IWEngine.CallOfDuty.Formats;

/// <summary>Reads pictures in .dds files.</summary>
public static class DdsFile
{
	public static Pixels Read( byte[] file )
	{
		const int head = 128;
		if ( file.Length < head || BitConverter.ToUInt32( file, 0 ) != 0x20534444 ) throw new InvalidDataException( "Not a DDS file" );
		int height = BitConverter.ToInt32( file, 12 ), width = BitConverter.ToInt32( file, 16 ), levels = Math.Max( 1, BitConverter.ToInt32( file, 28 ) );
		var format = BitConverter.ToUInt32( file, 84 ) switch
		{
			0x31545844 => PixelFormat.Dxt1,
			0x33545844 => PixelFormat.Dxt3,
			0x35545844 => PixelFormat.Dxt5,
			_ => throw new InvalidDataException( "A kind of DDS file that the game doesn't use" )
		};
		var all = new Pixels[levels];
		int at = head, count = 0;
		for ( ; count < levels; count++ )
		{
			int size = Pixels.SizeOf( format, width, height );
			if ( at + size > file.Length ) break;
			all[count] = new( format, width, height, file.AsSpan( at, size ).ToArray() );
			at += size;
			(width, height) = (Math.Max( 1, width / 2 ), Math.Max( 1, height / 2 ));
		}
		if ( count == 0 ) throw new InvalidDataException( "The file ends too early" );
		return all[0] with { Smaller = all.AsSpan( 1, count - 1 ).ToArray() };
	}
}
