using System;

namespace EvolutionEngine.Compression;

internal static class Lzf
{
	public static void Decode( ReadOnlySpan<byte> src, Span<byte> dst )
	{
		int read = 0, written = 0;
		while ( read < src.Length )
		{
			int control = src[read++];
			if ( control < 32 )
			{
				src.Slice( read, control + 1 ).CopyTo( dst[written..] );
				read += control + 1;
				written += control + 1;
				continue;
			}
			int length = control >> 5;
			if ( length == 7 ) length += src[read++];
			int from = written - ((control & 31) << 8) - src[read++] - 1;
			for ( length += 2; length > 0; length-- ) dst[written++] = dst[from++];
		}
		if ( written != dst.Length ) throw new InvalidDataException( $"LZF data expands to {written} bytes, expected {dst.Length}" );
	}
}
