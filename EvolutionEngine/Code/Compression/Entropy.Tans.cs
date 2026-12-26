using System;
using System.Numerics;

namespace EvolutionEngine.Compression;

internal static partial class Entropy
{
	struct TansEntry
	{
		public byte Symbol;
		public byte Bits;
		public ushort Base;
	}

	static byte[] DecodeTans( ReadOnlySpan<byte> body, int size )
	{
		if ( size < 5 || body.Length < 8 ) throw Corrupt( "tANS array too small" );
		var reader = new MsbReader( body );
		var weights = ReadWeights( ref reader, out int tableBits );
		var table = BuildTansTable( weights, tableBits );
		body = body[reader.BytesUsed..];

		var forward = new LsbReader( body );
		var backward = new LsbReader( body, true );
		var states = new int[5];
		for ( int i = 0; i < 5; i++ ) states[i] = (i & 1) == 0 ? forward.Read( tableBits ) : backward.Read( tableBits );

		// Five states take turns, and the direction alternates after each round.
		var output = new byte[size];
		int position = 0;
		for ( bool odd = false; position < size - 5; odd = !odd )
		{
			for ( int i = 0; i < 5 && position < size - 5; i++ )
			{
				var entry = table[states[i]];
				output[position++] = entry.Symbol;
				states[i] = entry.Base + (odd ? backward.Read( entry.Bits ) : forward.Read( entry.Bits ));
			}
		}
		foreach ( var state in states )
		{
			if ( state > 255 ) throw Corrupt( "bad final tANS state" );
			output[position++] = (byte)state;
		}
		if ( forward.BytesUsed + backward.BytesUsed != body.Length ) throw Corrupt( "tANS streams not fully used" );
		return output;
	}

	static List<(byte Symbol, int Weight)> ReadWeights( ref MsbReader reader, out int tableBits )
	{
		if ( reader.Read( 1 ) != 0 ) throw Corrupt( "unknown tANS description" );
		tableBits = (int)reader.Read( 2 ) + 8;
		int left = 1 << tableBits;
		var weights = new List<(byte Symbol, int Weight)>();
		if ( reader.Read( 1 ) == 1 )
		{
			int suffix = (int)reader.Read( 3 );
			int count = (int)reader.Read( 8 ) + 1;
			if ( count < 2 ) throw Corrupt( "too few tANS symbols" );
			var codes = ReadUnaryCodes( ref reader, count, out var ranges );
			var symbols = ReadSymbolRanges( ref reader, count, ranges );
			int average = 6;
			for ( int i = 0; i < count; i++ )
			{
				int bits = codes[i] + suffix;
				if ( bits > 15 ) throw Corrupt( "tANS weight too large" );
				int value = (int)reader.Read( bits ) + (1 << bits) - (1 << suffix);
				int quarter = average >> 2, limit = 2 * quarter;
				if ( value <= limit ) value = quarter + ZigZag( value );
				average += Math.Min( limit, value ) - quarter;
				left -= value + 1;
				if ( value < 0 || left < 0 ) throw Corrupt( "bad tANS weight" );
				weights.Add( (symbols[i], value + 1) );
			}
			if ( left != 0 ) throw Corrupt( "tANS weights incomplete" );
		}
		else
		{
			int count = (int)reader.Read( 3 ) + 1;
			int width = (int)reader.Read( BitOperations.Log2( (uint)tableBits ) + 1 );
			if ( width < 1 || width > tableBits ) throw Corrupt( "bad tANS description" );
			int weight = 0;
			for ( int i = 0; i < count; i++ )
			{
				var symbol = (byte)reader.Read( 8 );
				weight += (int)reader.Read( width );
				left -= weight;
				if ( weight == 0 || left <= 0 ) throw Corrupt( "bad tANS weight" );
				weights.Add( (symbol, weight) );
			}
			if ( left < weight || left <= 1 ) throw Corrupt( "bad tANS weight" );
			weights.Add( ((byte)reader.Read( 8 ), left) );
			weights.Sort( ( a, b ) => a.Symbol.CompareTo( b.Symbol ) );
			for ( int i = 1; i < weights.Count; i++ )
				if ( weights[i].Symbol == weights[i - 1].Symbol ) throw Corrupt( "repeated tANS symbol" );
		}
		if ( reader.Overrun ) throw Corrupt( "truncated tANS description" );
		return weights;
	}

	static TansEntry[] BuildTansTable( List<(byte Symbol, int Weight)> weights, int tableBits )
	{
		var table = new TansEntry[1 << tableBits];
		int spread = table.Length - weights.Count( x => x.Weight == 1 );

		// Symbols with a single state sit at the end. The rest are dealt over four interleaved regions.
		var cursors = new int[4];
		for ( int i = 1; i < 4; i++ ) cursors[i] = cursors[i - 1] + spread / 4 + (i - 1 < spread % 4 ? 1 : 0);
		int single = spread, dealt = 0;
		foreach ( var (symbol, weight) in weights )
		{
			if ( weight == 1 )
			{
				table[single++] = new TansEntry { Symbol = symbol, Bits = (byte)tableBits };
				continue;
			}
			int state = weight;
			for ( int region = 0; region < 4; region++ )
			{
				for ( int i = region - dealt & 3; i < weight; i += 4, state++ )
				{
					int bits = tableBits - BitOperations.Log2( (uint)state );
					table[cursors[region]++] = new TansEntry { Symbol = symbol, Bits = (byte)bits, Base = (ushort)((state << bits) - table.Length) };
				}
			}
			dealt += weight;
		}
		return table;
	}
}
