using System;
using System.IO;
using System.IO.Compression;

namespace IWEngine.CallOfDuty4.Formats;

/// <summary>Unpacks the game's .ff files. Unlike the later games these are not encrypted, only compressed.</summary>
static class FastFile
{
	const int Version = 5;

	public static byte[] Unpack( byte[] file )
	{
		if ( file.Length < 14 || !file.AsSpan( 0, 8 ).SequenceEqual( "IWffu100"u8 ) ) throw new InvalidDataException( "Not a Call of Duty 4 fast file" );
		int version = BitConverter.ToInt32( file, 8 );
		if ( version != Version ) throw new InvalidDataException( $"Unknown fast file version {version}" );

		// Two bytes of zlib header come first, and s&box only allows the plain kind
		using var packed = new DeflateStream( new MemoryStream( file, 14, file.Length - 14 ), CompressionMode.Decompress );
		var head = new byte[4];
		packed.ReadExactly( head );

		// The first number is the size of everything after the block sizes
		using var image = new MemoryStream( BitConverter.ToInt32( head ) + 44 );
		image.Write( head );
		packed.CopyTo( image );
		return image.ToArray();
	}
}
