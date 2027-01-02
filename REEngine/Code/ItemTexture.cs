using System;
using System.IO;

namespace REEngine;

/// <summary>Block compressed, single-layer TEX 240606151 colour surfaces.</summary>
internal sealed class ItemTexture
{
	internal readonly int Width, Height;
	internal readonly bool Bc7;
	internal readonly record struct Level( int Start, int Stride, int RowSize, int Rows );
	internal readonly Level[] Levels;

	// The mip table has at most 15 entries of 16 bytes each.
	internal const int HeaderSize = 40 + 15 * 16;

	internal ItemTexture( AssetData file, int length, bool coverage = false )
	{
		if ( file.I32( 0 ) != 0x584554 || file.I32( 4 ) != 240606151 ||
			file.U16( 12 ) != 1 || file.Byte( 14 ) != 1 || file.Byte( 15 ) % 16 != 0 )
			throw new InvalidDataException( "Unsupported TEX header" );

		int format = file.I32( 16 );
		if ( format is not (72 or 99) && !(coverage && format == 98) ) throw new InvalidDataException( $"Unsupported colour format {format}" );
		Bc7 = format != 72;
		Width = file.U16( 8 );
		Height = file.U16( 10 );
		int count = file.Byte( 15 ) / 16;
		if ( Width is < 4 or > 8192 || Height is < 4 or > 8192 || count < 1 ||
			count > 1 + Math.Log2( Math.Max( Width, Height ) ) )
			throw new InvalidDataException( "Invalid item texture dimensions" );

		Levels = new Level[count];
		for ( int i = 0; i < count; i++ )
		{
			int address = 40 + 16 * i;
			int stride = file.I32( address + 8 );
			int size = file.I32( address + 12 );
			long offset = BitConverter.ToInt64( file.Bytes, file.Range( address, 8 ) );
			if ( offset < 40 + count * 16 || size <= 0 || offset > length - size )
				throw new InvalidDataException( "Invalid TEX mip range" );
			int width = Math.Max( 1, Width >> i );
			int height = Math.Max( 1, Height >> i );
			int rowSize = ((width + 3) / 4) * (Bc7 ? 16 : 8);
			int rows = (height + 3) / 4;
			if ( stride < rowSize || (rows - 1L) * stride + rowSize > size )
				throw new InvalidDataException( "Truncated TEX level" );

			Levels[i] = new Level( (int)offset, stride, rowSize, rows );
		}
	}

	internal void Copy( byte[] file, int level, Span<byte> target )
	{
		// The on-disk pitch can be larger than a row of compressed blocks.
		var mip = Levels[level];
		if ( target.Length != mip.RowSize * mip.Rows )
			throw new InvalidDataException( "Unexpected mip dimensions" );

		for ( int y = 0; y < mip.Rows; ++y )
			file.AsSpan( mip.Start + y * mip.Stride, mip.RowSize ).CopyTo( target[(y * mip.RowSize)..] );
	}
}
