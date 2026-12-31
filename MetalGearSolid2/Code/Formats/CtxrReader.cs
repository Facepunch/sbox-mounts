using System;
using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

public enum PixelFormat { Bgra8 }

public sealed record CtxrImage( int Width, int Height, PixelFormat Format, IReadOnlyList<byte[]> Mips );

/// <summary>Reads MGS2 Master Collection .ctxr textures. Layout: docs/formats/ctxr.md.</summary>
public static class CtxrReader
{
	const int DataStart = 0x80;

	static int Align32( int p ) => (p + 31) & ~31;

	public static CtxrImage Read( ReadOnlySpan<byte> data )
	{
		var c = new BinaryCursor( data, "ctxr", bigEndian: true );
		if ( c.Length < DataStart || data[0] != 'T' || data[1] != 'X' || data[2] != 'T' || data[3] != 'R' )
			throw new FormatException( "ctxr: bad magic or header too short" );

		c.Seek( 0x08 );
		int width = c.U16(), height = c.U16();
		if ( width == 0 || height == 0 || width > 8192 || height > 8192 )
			throw new FormatException( $"ctxr: bad size {width}x{height}" );

		c.Seek( 0x26 );
		int mipCount = Math.Max( 1, (int)c.U8() );

		c.Seek( DataStart );
		var mips = new List<byte[]>( mipCount );
		int w = width, h = height;
		for ( int i = 0; i < mipCount; i++ )
		{
			c.Seek( Align32( c.Position ) );
			int size = c.I32();
			int expected = w * h * 4;
			if ( size != expected )
				throw new FormatException( $"ctxr: mip {i} is {size} bytes, expected {expected} for {w}x{h}" );
			mips.Add( c.Bytes( size ).ToArray() );
			w = Math.Max( 1, w / 2 );
			h = Math.Max( 1, h / 2 );
		}

		return new CtxrImage( width, height, PixelFormat.Bgra8, mips );
	}
}
