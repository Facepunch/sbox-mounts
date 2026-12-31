using System;

namespace EvolutionEngine.Compression;

internal static partial class LzDecoder
{
	static void DecodeKraken( ReadOnlySpan<byte> body, int mode, ref LzOutput output, int size, ref int work )
	{
		if ( mode > 1 || body[0] >= 0x80 ) throw Entropy.Corrupt( "unknown Kraken mode" );
		bool delta = mode == 0;
		var literals = Entropy.Read( ref body, size, ref work );
		var commands = Entropy.Read( ref body, size, ref work );
		var codes = new SideCodes( ref body, commands.Length, size >> 2, ref work );
		codes.Resolve( body, out var offsets, out var lengths );

		int recent0 = 8, recent1 = 8, recent2 = 8;
		int nextOffset = 0, nextLength = 0;
		foreach ( int command in commands )
		{
			int count = command & 3, length = (command >> 2 & 15) + 2;
			if ( count == 3 ) count = lengths[nextLength++];
			if ( delta ) output.CopyDelta( ref literals, count, recent0 );
			else output.CopyRaw( ref literals, count );

			int slot = command >> 6;
			int distance = slot switch { 0 => recent0, 1 => recent1, 2 => recent2, _ => offsets[nextOffset++] };
			if ( slot >= 2 ) recent2 = recent1;
			if ( slot >= 1 ) recent1 = recent0;
			recent0 = distance;

			if ( length == 17 ) length = 14 + lengths[nextLength++];
			output.CopyMatch( distance, length );
		}
		if ( delta ) output.CopyDelta( ref literals, output.Left, recent0 );
		else output.CopyRaw( ref literals, output.Left );
		if ( !literals.IsEmpty || nextOffset != offsets.Length || nextLength != lengths.Length ) throw Entropy.Corrupt( "Kraken chunk not fully used" );
	}
}
