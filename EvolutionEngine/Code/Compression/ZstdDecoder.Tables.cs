using System;
using System.Numerics;

namespace EvolutionEngine.Compression;

internal sealed partial class ZstdDecoder
{
	record struct Entry( byte Symbol, byte Bits, ushort Next );

	sealed record Table( int Bits, Entry[] Entries );

	sealed class Tables
	{
		public Table Literals, LiteralLengths, Offsets, MatchLengths;
		public readonly int[] Recent = [1, 4, 8];

		public Tables() { }

		public Tables( Tables other )
		{
			(Literals, LiteralLengths, Offsets, MatchLengths) = (other.Literals, other.LiteralLengths, other.Offsets, other.MatchLengths);
			other.Recent.CopyTo( Recent, 0 );
		}
	}

	static readonly int[] LiteralLengthBase = [.. Enumerable.Range( 0, 16 ), 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536];
	static readonly int[] LiteralLengthBits = [.. new int[16], 1, 1, 1, 1, 2, 2, 3, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
	static readonly int[] MatchLengthBase = [.. Enumerable.Range( 3, 32 ), 35, 37, 39, 41, 43, 47, 51, 59, 67, 83, 99, 131, 259, 515, 1027, 2051, 4099, 8195, 16387, 32771, 65539];
	static readonly int[] MatchLengthBits = [.. new int[32], 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

	static readonly Table DefaultLiteralLengths = BuildFseTable( [4, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2, 1, 1, 1, 1, 1, -1, -1, -1, -1], 6 );
	static readonly Table DefaultOffsets = BuildFseTable( [1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1], 5 );
	static readonly Table DefaultMatchLengths = BuildFseTable( [1, 4, 3, 2, 2, 2, 2, 2, 2, .. Enumerable.Repeat( 1, 37 ), -1, -1, -1, -1, -1, -1, -1], 6 );

	static Table ReadSequenceTable( ref ReadOnlySpan<byte> src, int mode, Table previous, Table standard, int maxBits, int maxSymbol )
	{
		if ( mode == 0 ) return standard;
		if ( mode == 2 ) return ReadFseTable( ref src, maxBits, maxSymbol );
		if ( mode == 3 ) return previous ?? throw new InvalidDataException( "Missing Zstandard sequence table" );
		var symbol = src[0];
		src = src[1..];
		return symbol <= maxSymbol ? new Table( 0, [new Entry( symbol, 0, 0 )] ) : throw new InvalidDataException( "Bad Zstandard symbol" );
	}

	static Table ReadFseTable( ref ReadOnlySpan<byte> src, int maxBits, int maxSymbol )
	{
		var reader = new LsbReader( src );
		int tableBits = reader.Read( 4 ) + 5;
		if ( tableBits > maxBits ) throw new InvalidDataException( "Zstandard table too large" );
		var weights = new int[maxSymbol + 1];
		int left = 1 << tableBits;
		for ( int symbol = 0; left > 0; )
		{
			// Values below the threshold are one bit shorter.
			int bits = BitOperations.Log2( (uint)left + 1 ) + 1;
			int threshold = (1 << bits) - 2 - left;
			reader.Refill();
			int value = (int)reader.Bits & (1 << bits) - 1, low = value & (1 << bits - 1) - 1;
			reader.Consume( low < threshold ? bits - 1 : bits );
			if ( low < threshold ) value = low;
			else if ( value > low ) value -= threshold;

			int weight = value - 1;
			weights[symbol++] = weight;
			left -= Math.Abs( weight );
			if ( weight != 0 ) continue;
			int skip;
			do symbol += skip = reader.Read( 2 );
			while ( skip == 3 );
		}
		if ( left != 0 ) throw new InvalidDataException( "Bad Zstandard table" );
		src = src[reader.BytesUsed..];
		return BuildFseTable( weights, tableBits );
	}

	static Table BuildFseTable( int[] weights, int tableBits )
	{
		int size = 1 << tableBits, high = size;
		var symbols = new byte[size];
		var next = new int[weights.Length];
		for ( int i = 0; i < weights.Length; i++ )
		{
			next[i] = Math.Abs( weights[i] );
			if ( weights[i] < 0 ) symbols[--high] = (byte)i;
		}
		int position = 0, step = (size >> 1) + (size >> 3) + 3;
		for ( int i = 0; i < weights.Length; i++ )
		{
			for ( int j = 0; j < weights[i]; j++ )
			{
				symbols[position] = (byte)i;
				do position = position + step & size - 1;
				while ( position >= high );
			}
		}
		var entries = new Entry[size];
		for ( int i = 0; i < size; i++ )
		{
			int state = next[symbols[i]]++;
			int bits = tableBits - BitOperations.Log2( (uint)state );
			entries[i] = new Entry( symbols[i], (byte)bits, (ushort)((state << bits) - size) );
		}
		return new Table( tableBits, entries );
	}

	static Table ReadHuffmanTable( ref ReadOnlySpan<byte> src )
	{
		var weights = new List<int>( 256 );
		int header = src[0];
		src = src[1..];
		if ( header >= 128 )
		{
			for ( int i = 0; i < header - 127; i++ ) weights.Add( (i & 1) == 0 ? src[i / 2] >> 4 : src[i / 2] & 15 );
			src = src[((header - 126) / 2)..];
		}
		else
		{
			ReadCompressedWeights( src[..header], weights );
			src = src[header..];
		}

		// The last weight is implied, because the total is a power of two.
		int total = weights.Sum( x => 1 << x >> 1 );
		int tableBits = BitOperations.Log2( (uint)total ) + 1;
		int rest = (1 << tableBits) - total;
		if ( total == 0 || tableBits > 11 || !BitOperations.IsPow2( rest ) || weights.Count > 255 ) throw new InvalidDataException( "Bad Zstandard literal table" );
		weights.Add( BitOperations.Log2( (uint)rest ) + 1 );

		var entries = new Entry[1 << tableBits];
		int slot = 0;
		for ( int weight = 1; weight <= tableBits; weight++ )
		{
			for ( int symbol = 0; symbol < weights.Count; symbol++ )
			{
				if ( weights[symbol] != weight ) continue;
				entries.AsSpan( slot, 1 << weight - 1 ).Fill( new Entry( (byte)symbol, (byte)(tableBits + 1 - weight), 0 ) );
				slot += 1 << weight - 1;
			}
		}
		return new Table( tableBits, entries );
	}

	static void ReadCompressedWeights( ReadOnlySpan<byte> src, List<int> weights )
	{
		var table = ReadFseTable( ref src, 6, 255 );
		var reader = new BackwardReader( src );
		int state = reader.Read( table.Bits ), other = reader.Read( table.Bits );
		while ( true )
		{
			// The two states take turns until one of them runs out of bits.
			var entry = table.Entries[state];
			weights.Add( entry.Symbol );
			state = entry.Next + reader.Read( entry.Bits );
			(state, other) = (other, state);
			if ( reader.Position >= 0 ) continue;
			weights.Add( table.Entries[state].Symbol );
			return;
		}
	}
}
