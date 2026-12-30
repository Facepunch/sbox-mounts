using System;
using System.IO;

namespace BlueCastle;

internal sealed class ItemTexture
{
	internal readonly int Width, Height;
	internal readonly bool Dxt5;
	internal readonly record struct Level( int Offset, int Length );
	internal readonly Level[] Levels;

	ItemTexture( ReadOnlySpan<byte> data, int table, int origin )
	{
		Width = BitConverter.ToUInt16( data[4..] );
		Height = BitConverter.ToUInt16( data[6..] );
		Dxt5 = data[8] == 10;
		int count = data[10];
		if ( Width is < 4 or > 8192 || Height is < 4 or > 8192 ||
			count < 1 || count > 1 + Math.Log2( Math.Max( Width, Height ) ) ||
			table < 20 || table > data.Length - 16 * count )
			throw new InvalidDataException( "Invalid item texture header" );

		Levels = new Level[count];
		for ( int i = 0; i < count; ++i )
		{
			int pos = table + 16 * i;
			int offset = BitConverter.ToInt32( data[pos..] );
			int length = BitConverter.ToInt32( data[(pos + 4)..] );
			int columns = (Math.Max( 1, Width >> i ) + 3) / 4;
			int rows = (Math.Max( 1, Height >> i ) + 3) / 4;
			if ( offset < table + 16 * count || length != rows * columns * (Dxt5 ? 16 : 8) || offset > data.Length - length )
				throw new InvalidDataException( "Invalid item mip level" );

			Levels[i] = new( origin + offset, length );
		}
	}

	internal static ItemTexture Read( byte[] bytes, Entry entry )
	{
		var data = entry.View( bytes );
		if ( data.Length < 24 || data[0] is not (0 or 7) || data[1] != 1 || data[2] != 1 ||
			data[8] is not (8 or 10) ) return null;

		return new ItemTexture( data, BitConverter.ToInt32( data[16..] ), entry.Offset );
	}
}
