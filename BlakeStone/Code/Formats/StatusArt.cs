using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace BlakeStone;

// Relative HUD art is contiguous within each group even across the three BS6 revisions.
internal sealed class StatusArt
{
	internal readonly record struct Pic( int Width, int Height, byte[] Pixels );
	internal readonly Pic[] Pages = new Pic[51];

	internal StatusArt( byte[] nodes, byte[] offsets, byte[] data )
	{
		if ( offsets.Length % 3 != 0 ) throw new InvalidDataException( "Invalid VGAHEAD size" );
		var (gun, number, heart, beat, top) = (offsets.Length / 3 - 1) switch
		{
			212 => (104, 111, 128, 132, 161),
			223 => (106, 113, 130, 134, 163),
			225 => (109, 116, 133, 137, 166),
			_ => throw new InvalidDataException( "Unknown BS6 graphics revision" )
		};
		var sizes = InfoFont.Expand( nodes, offsets, data, 0 );
		int current = 0;
		void Load( int first, int count )
		{
			for ( int page = first; page < first + count; page++ )
			{
				int offset = (page - 6) * 4;
				if ( offset + 4 > sizes.Length ) throw new InvalidDataException( "Incomplete picture directory" );
				int width = ReadUInt16LittleEndian( sizes.AsSpan( offset ) );
				int height = ReadUInt16LittleEndian( sizes.AsSpan( offset + 2 ) );
				var raw = InfoFont.Expand( nodes, offsets, data, page );
				if ( width is < 1 or > 512 || width % 4 != 0 || height is < 1 or > 512 || raw.Length != width * height )
					throw new InvalidDataException( $"Invalid VGA page {page}" );
				var pixels = new byte[raw.Length];
				for ( int i = 0; i < pixels.Length; i++ ) pixels[i] = raw[(i & 3) * (raw.Length / 4) + i / 4];
				Pages[current++] = new Pic( width, height, pixels );
			}
		}
		Load( gun, 7 );
		Load( number, 11 );
		Load( heart, 3 );
		Load( beat, 28 );
		Load( top, 2 );
	}
}
