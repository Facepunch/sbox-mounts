using System;

namespace BlakeStone;

internal readonly record struct HandArt( int Size, int GripX, int GripY, int MuzzleX, int MuzzleY, int Pitch, int Sprite )
{
	internal static HandArt Profile( int rank ) => rank switch
	{
		0 => new( 24, 38, 37, 25, 30, 0, -1 ),
		1 or 5 => new( 23, 38, 58, 27, 48, 0, 25 ),
		2 => new( 29, 42, 54, 7, 51, -15, 28 ),
		3 => new( 30, 49, 57, 8, 46, -15, 29 ),
		4 => new( 30, 52, 56, 8, 51, -15, 47 ),
		_ => throw new ArgumentOutOfRangeException( nameof( rank ) )
	};

	internal static byte[] Pixels( int rank, VSwap pictures, StatusArt hud )
	{
		var pixels = new byte[64 * 64 * 4];
		if ( rank == 0 )
		{
			var picture = hud.Pages[0];
			if ( picture.Width != 56 || picture.Height != 48 ) throw new InvalidOperationException( "Invalid Auto-Charge HUD picture" );
			for ( int y = 4; y <= 43; y++ )
				for ( int x = 4; x <= 54; x++ )
				{
					byte index = picture.Pixels[y * 56 + x];
					if ( index < 0x90 ) pictures.WriteColor( index, pixels.AsSpan( ((y + 8) * 64 + x + 4) * 4 ) );
				}
		}
		else
		{
			pictures.WriteRgba( pictures.SpriteStart + Profile( rank ).Sprite, pixels );
			if ( rank == 1 )
				for ( int y = 46; y <= 50; y++ ) pixels.AsSpan( y * 256, 26 * 4 ).Clear();
		}
		return pixels;
	}
}
