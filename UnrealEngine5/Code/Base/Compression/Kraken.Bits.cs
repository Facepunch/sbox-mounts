namespace UnrealEngine5;

internal sealed partial class Kraken
{
	// Table descriptions and match distances are MSB first. The entropy
	// payloads read low bits first, with interleaved streams from both ends.
	ref struct Bits( ReadOnlySpan<byte> source, bool reverse = false )
	{
		readonly ReadOnlySpan<byte> data = source;
		int position;
		uint pending;
		int available;

		public readonly int Used => position - available / 8;

		public int Read( int count )
		{
			Check( (uint)count <= 24 );
			while ( available < count )
			{
				pending = (pending << 8) | (reverse ? data[^(position + 1)] : data[position]);
				position++;
				available += 8;
			}

			available -= count;
			return (int)(pending >> available) & ((1 << count) - 1);
		}

		public int Unary()
		{
			int zeros = 0;
			while ( Read( 1 ) == 0 ) Check( ++zeros < 32 );
			return zeros;
		}

		public int Implicit( int width ) => Read( width ) + (1 << width);
		public int Gamma( int extra ) => Implicit( Unary() + extra ) - (1 << extra);

		public int PeekLow()
		{
			while ( available < 11 && position < data.Length )
			{
				pending |= (uint)(reverse ? data[^(position + 1)] : data[position]) << available;
				position++;
				available += 8;
			}
			return (int)pending & 2047;
		}

		public void Consume( int count )
		{
			Check( count <= available );
			pending >>= count;
			available -= count;
		}
	}

	static int Signed( int value ) => (value >> 1) ^ -(value & 1);

	// Huffman and tANS share a sparse alphabet. Unary prefixes for the code
	// lengths and the alternating runs of present and absent symbols come first.
	static void ReadAlphabet( ref Bits bits, scoped Span<byte> symbols, scoped Span<int> values, int rice )
	{
		int count = symbols.Length;
		int ranges = 0;
		if ( count < 256 )
		{
			int limit = 2 * Math.Min( count, 257 - count );
			int width = int.Log2( limit - 1 );
			int cutoff = (2 << width) - limit;
			ranges = bits.Read( width );
			if ( ranges >= cutoff ) ranges = (ranges << 1) + bits.Read( 1 ) - cutoff;
		}

		Span<int> runs = stackalloc int[ranges];
		for ( int i = 0; i < count; i++ ) values[i] = bits.Unary();
		for ( int i = 0; i < runs.Length; i++ ) runs[i] = bits.Unary();
		if ( rice > 0 )
			for ( int i = 0; i < count; i++ ) values[i] = (values[i] << rice) | bits.Read( rice );

		int index = 0, symbol = 0;
		for ( int i = 0; i <= ranges; i++ )
		{
			if ( i < ranges && ((ranges - i) & 1) != 0 )
			{
				symbol += bits.Implicit( runs[i] + 1 ) - 1;
				continue;
			}
			int length = i == ranges ? count - index : bits.Implicit( runs[i] );
			Check( symbol + length <= 256 && index + length <= count );
			for ( int j = 0; j < length; j++ ) symbols[index++] = (byte)symbol++;
		}
	}
}
