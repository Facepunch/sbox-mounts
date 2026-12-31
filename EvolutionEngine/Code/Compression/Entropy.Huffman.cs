using System;
using System.Numerics;

namespace EvolutionEngine.Compression;

internal static partial class Entropy
{
	const int MaxCodeLength = 11;

	static byte[] DecodeHuffman( ReadOnlySpan<byte> body, int size, bool sixStreams )
	{
		var reader = new MsbReader( body );
		var table = ReadHuffmanTable( ref reader );
		body = body[reader.BytesUsed..];
		var output = new byte[size];
		if ( !sixStreams )
		{
			DecodeStreams( body, output, table );
			return output;
		}
		int split = body[0] | body[1] << 8 | body[2] << 16;
		int half = (size + 1) / 2;
		body = body[3..];
		DecodeStreams( body[..split], output.AsSpan( 0, half ), table );
		DecodeStreams( body[split..], output.AsSpan( half ), table );
		return output;
	}

	// The first stream has its own bytes. The other two share a region and run towards each other.
	static void DecodeStreams( ReadOnlySpan<byte> src, Span<byte> dst, ushort[] table )
	{
		int split = src[0] | src[1] << 8;
		var shared = src[(2 + split)..];
		var a = new LsbReader( src.Slice( 2, split ) );
		var b = new LsbReader( shared, true );
		var c = new LsbReader( shared );
		int i = 0;
		for ( ; i + 3 <= dst.Length; i += 3 )
		{
			dst[i] = Symbol( ref a, table );
			dst[i + 1] = Symbol( ref b, table );
			dst[i + 2] = Symbol( ref c, table );
		}
		if ( i < dst.Length ) dst[i++] = Symbol( ref a, table );
		if ( i < dst.Length ) dst[i] = Symbol( ref b, table );
		if ( a.BytesUsed != split || b.BytesUsed + c.BytesUsed != shared.Length ) throw Corrupt( "Huffman streams not fully used" );
	}

	static byte Symbol( ref LsbReader reader, ushort[] table )
	{
		reader.Refill();
		int entry = table[(int)reader.Bits & (1 << MaxCodeLength) - 1];
		reader.Consume( entry >> 8 );
		return (byte)entry;
	}

	static ushort[] ReadHuffmanTable( ref MsbReader reader )
	{
		var symbols = new List<byte>[MaxCodeLength + 1];
		for ( int i = 0; i < symbols.Length; i++ ) symbols[i] = [];
		if ( reader.Read( 1 ) == 1 )
		{
			if ( reader.Read( 1 ) != 0 ) throw Corrupt( "unknown Huffman description" );
			ReadCodeLengths( ref reader, symbols );
		}
		else if ( reader.Read( 1 ) == 1 ) ReadDenseCodeLengths( ref reader, symbols );
		else ReadSparseCodeLengths( ref reader, symbols );
		if ( reader.Overrun ) throw Corrupt( "truncated Huffman description" );

		var table = new ushort[1 << MaxCodeLength];
		int slot = 0;
		for ( int length = 1; length <= MaxCodeLength; length++ )
		{
			foreach ( var symbol in symbols[length] )
			{
				int end = slot + (1 << MaxCodeLength - length);
				if ( end > table.Length ) throw Corrupt( "Huffman code overfull" );
				for ( ; slot < end; slot++ ) table[ReverseCode( slot )] = (ushort)(symbol | length << 8);
			}
		}
		if ( slot != table.Length ) throw Corrupt( "Huffman code incomplete" );
		return table;
	}

	static int ReverseCode( int code )
	{
		int reversed = 0;
		for ( int i = 0; i < MaxCodeLength; i++, code >>= 1 ) reversed = reversed << 1 | code & 1;
		return reversed;
	}

	static void ReadCodeLengths( ref MsbReader reader, List<byte>[] symbols )
	{
		int suffix = (int)reader.Read( 2 );
		int count = (int)reader.Read( 8 ) + 1;
		var codes = ReadUnaryCodes( ref reader, count, out var ranges );
		if ( codes.Any( x => x >= 256 ) || ranges.Any( x => x >= 256 ) ) throw Corrupt( "Huffman code length too long" );
		var lengths = new int[count];
		int running = 30;
		for ( int i = 0; i < count; i++ )
		{
			int delta = ZigZag( codes[i] << suffix | (int)reader.Read( suffix ) );
			lengths[i] = delta + (running >> 2) + 1;
			running += delta;
		}
		var ascending = ReadSymbolRanges( ref reader, count, ranges );
		for ( int i = 0; i < count; i++ ) AddSymbol( symbols, lengths[i], ascending[i] );
	}

	static void ReadSparseCodeLengths( ref MsbReader reader, List<byte>[] symbols )
	{
		int count = (int)reader.Read( 8 );
		int width = (int)reader.Read( 3 );
		if ( count < 2 || width > 4 ) throw Corrupt( "bad Huffman description" );
		for ( int i = 0; i < count; i++ )
		{
			var symbol = (byte)reader.Read( 8 );
			AddSymbol( symbols, (int)reader.Read( width ) + 1, symbol );
		}
	}

	static void ReadDenseCodeLengths( ref MsbReader reader, List<byte>[] symbols )
	{
		int suffix = (int)reader.Read( 2 );
		bool skipGap = reader.Read( 1 ) == 1;
		int average = 32, coded = 0, symbol = 0;
		while ( symbol < 256 )
		{
			if ( !skipGap ) symbol += ReadGamma( ref reader );
			skipGap = false;
			if ( symbol >= 256 ) break;
			int count = ReadGamma( ref reader );
			if ( symbol + count > 256 ) throw Corrupt( "Huffman symbol out of range" );
			coded += count;
			for ( ; count > 0; count-- )
			{
				int zeros = reader.LeadingZeros();
				if ( zeros > 20 >> suffix ) throw Corrupt( "Huffman code length too long" );
				reader.Consume( zeros + 1 );
				int length = ZigZag( zeros << suffix | (int)reader.Read( suffix ) ) + (average + 2 >> 2);
				average = length + (3 * average + 2 >> 2);
				AddSymbol( symbols, length, (byte)symbol++ );
			}
		}
		if ( symbol != 256 || coded < 2 ) throw Corrupt( "bad Huffman description" );
	}

	static void AddSymbol( List<byte>[] symbols, int length, byte symbol )
	{
		if ( length is < 1 or > MaxCodeLength ) throw Corrupt( "Huffman code length out of range" );
		symbols[length].Add( symbol );
	}

	static int ReadGamma( ref MsbReader reader )
	{
		int zeros = reader.LeadingZeros();
		if ( zeros >= 8 ) throw Corrupt( "Huffman symbol run too long" );
		reader.Consume( zeros + 1 );
		return (2 << zeros) + (int)reader.Read( zeros + 1 ) - 1;
	}

	/// <summary>Reads one unary code per symbol, then the codes which describe the symbol ranges.</summary>
	static int[] ReadUnaryCodes( ref MsbReader reader, int count, out int[] ranges )
	{
		ranges = new int[count == 256 ? 0 : ReadTruncatedBinary( ref reader, 2 * Math.Min( 257 - count, count ) )];
		var codes = new int[count];
		for ( int i = 0; i < codes.Length; i++ ) codes[i] = ReadUnary( ref reader );
		for ( int i = 0; i < ranges.Length; i++ ) ranges[i] = ReadUnary( ref reader );
		return codes;
	}

	static int ReadUnary( ref MsbReader reader )
	{
		int total = 0;
		while ( true )
		{
			int zeros = reader.LeadingZeros();
			total += zeros;
			if ( total >= 4096 ) throw Corrupt( "unary code too long" );
			reader.Consume( zeros == 32 ? 32 : zeros + 1 );
			if ( zeros < 32 ) return total;
		}
	}

	static int ReadTruncatedBinary( ref MsbReader reader, int count )
	{
		int bits = BitOperations.Log2( (uint)count - 1 ) + 1;
		int unused = (1 << bits) - count;
		int value = (int)reader.Peek( bits );
		bool isLong = value >> 1 >= unused;
		reader.Consume( isLong ? bits : bits - 1 );
		return isLong ? value - unused : value >> 1;
	}

	/// <summary>Reads which symbols are used, as alternating gaps and runs.</summary>
	static byte[] ReadSymbolRanges( ref MsbReader reader, int count, int[] ranges )
	{
		var symbols = new byte[count];
		int symbol = 0, used = 0, next = 0;
		if ( ranges.Length % 2 == 1 ) symbol = ReadGap( ref reader, ranges[next++] );
		while ( next < ranges.Length )
		{
			int exponent = ranges[next++];
			if ( exponent > 8 ) throw Corrupt( "symbol range too long" );
			int run = (int)reader.Read( exponent ) + (1 << exponent);
			int gap = ReadGap( ref reader, ranges[next++] );
			if ( symbol + run > 256 || used + run >= count ) throw Corrupt( "bad symbol ranges" );
			for ( ; run > 0; run-- ) symbols[used++] = (byte)symbol++;
			symbol += gap;
		}
		if ( symbol + count - used > 256 || used >= count ) throw Corrupt( "bad symbol ranges" );
		while ( used < count ) symbols[used++] = (byte)symbol++;
		return symbols;
	}

	static int ReadGap( ref MsbReader reader, int exponent )
	{
		if ( exponent > 7 ) throw Corrupt( "symbol gap too long" );
		return (int)reader.Read( exponent + 1 ) + (2 << exponent) - 1;
	}

	static int ZigZag( int value ) => value >> 1 ^ -(value & 1);
}
