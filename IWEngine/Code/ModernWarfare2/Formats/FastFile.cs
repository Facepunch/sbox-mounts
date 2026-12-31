using System;
using System.IO;
using System.IO.Compression;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>Unpacks the game's .ff files. They are signed and compressed, but not encrypted.</summary>
static class FastFile
{
	const int Version = 276, HeadSize = 21;
	/// <summary>The files are cut into pieces of this size. The first holds the signature.</summary>
	const int Piece = 0x2000;
	/// <summary>Checksums of this many pieces fill one piece, which comes before them.</summary>
	const int Checked = Piece / 32;

	public static byte[] Unpack( byte[] file )
	{
		if ( file.Length < HeadSize || !(file.AsSpan( 0, 8 ).SequenceEqual( "IWff0100"u8 ) || file.AsSpan( 0, 8 ).SequenceEqual( "IWffu100"u8 )) ) throw new InvalidDataException( "Not a Modern Warfare 2 fast file" );
		int version = BitConverter.ToInt32( file, 8 );
		if ( version != Version ) throw new InvalidDataException( $"Unknown fast file version {version}" );

		var stream = new MemoryStream( file.Length );
		if ( file.AsSpan( HeadSize ).StartsWith( "IWffs100"u8 ) )
			for ( int at = HeadSize + Piece * 2, piece = 0; at < file.Length; at += Piece )
			{
				if ( piece++ == Checked ) piece = 0;
				else stream.Write( file, at, Math.Min( Piece, file.Length - at ) );
			}
		else stream.Write( file, HeadSize, file.Length - HeadSize );

		// Two bytes of zlib header come first, and s&box only allows the plain kind
		stream.Position = 2;
		using var packed = new DeflateStream( stream, CompressionMode.Decompress );
		var head = new byte[Zone.HeadSize];
		packed.ReadExactly( head );
		// The first number is the size of everything after the block sizes
		var image = new byte[Zone.HeadSize + BitConverter.ToInt32( head )];
		head.CopyTo( image, 0 );
		int have = Zone.HeadSize;
		while ( have < image.Length && packed.Read( image, have, image.Length - have ) is > 0 and var count ) have += count;
		if ( have < image.Length ) Array.Resize( ref image, have );
		return image;
	}
}
