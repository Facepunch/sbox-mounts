namespace UnrealEngine5;

internal sealed partial class Kraken
{
	readonly record struct Transition( byte Symbol, byte Bits, ushort Base );

	static void DecodeAns( ReadOnlySpan<byte> data, Span<byte> output )
	{
		var bits = new Bits( data );
		Check( bits.Read( 1 ) == 0 );
		int width = 8 + bits.Read( 2 );
		Span<Transition> table = stackalloc Transition[1 << width];
		Span<int> weights = stackalloc int[256];
		weights.Clear();
		if ( bits.Read( 1 ) == 1 )
		{
			int baseBits = bits.Read( 3 );
			int count = bits.Read( 8 ) + 1;
			Span<byte> symbols = stackalloc byte[count];
			Span<int> codes = stackalloc int[count];
			ReadAlphabet( ref bits, symbols, codes, 0 );
			int average = 6;
			for ( int i = 0; i < count; i++ )
			{
				int prediction = average >> 2;
				int value = bits.Implicit( baseBits + codes[i] ) - (1 << baseBits);
				if ( value <= 2 * prediction ) value = prediction + Signed( value );
				weights[symbols[i]] = value + 1;
				average += Math.Min( value, 2 * prediction ) - prediction;
			}
		}
		else
		{
			int count = bits.Read( 3 ) + 1;
			int deltaBits = bits.Read( 4 );
			int weight = 0, remaining = table.Length;
			for ( int i = 0; i < count; i++ )
			{
				int symbol = bits.Read( 8 );
				weight += bits.Read( deltaBits );
				weights[symbol] = weight;
				remaining -= weight;
			}
			weights[bits.Read( 8 )] = remaining;
		}

		// Singletons occupy the tail. All other frequencies are distributed
		// round-robin over four contiguous sections of the state table.
		int tail = table.Length, total = 0;
		foreach ( int weight in weights )
		{
			total += weight;
			if ( weight == 1 ) tail--;
		}
		Check( total == table.Length );
		Span<int> cursor = stackalloc int[4];
		for ( int i = 0; i < 4; i++ ) cursor[i] = i * (tail / 4) + Math.Min( i, tail % 4 );
		int assigned = 0;
		for ( int symbol = 0; symbol < 256; symbol++ )
		{
			int weight = weights[symbol];
			if ( weight == 0 ) continue;
			if ( weight == 1 )
			{
				table[tail++] = new( (byte)symbol, (byte)width, 0 );
				continue;
			}

			Check( weight > 0 && weight <= table.Length );
			int state = weight;
			for ( int j = 0; j < 4; j++ )
			{
				int end = state + ((weight + ((assigned - j - 1) & 3)) >> 2);
				for ( ; state < end; state++ )
				{
					int shift = width - int.Log2( state );
					int next = (state << shift) - table.Length;
					table[cursor[j]++] = new( (byte)symbol, (byte)shift, (ushort)next );
				}
			}
			assigned += weight;
		}

		data = data[bits.Used..];
		var front = new Bits( data );
		var back = new Bits( data, reverse: true );
		Span<int> states = stackalloc int[5];
		for ( int i = 0; i < 5; i++ )
		{
			ref var source = ref (i % 2 == 0 ? ref front : ref back);
			states[i] = source.PeekLow() & (table.Length - 1);
			source.Consume( width );
		}

		for ( int i = 0; i < output.Length - 5; i++ )
		{
			ref var source = ref (i % 10 < 5 ? ref front : ref back);
			ref int state = ref states[i % 5];
			var entry = table[state];
			output[i] = entry.Symbol;
			state = entry.Base + (source.PeekLow() & ((1 << entry.Bits) - 1));
			source.Consume( entry.Bits );
		}
		Check( front.Used + back.Used == data.Length );
		for ( int i = 0; i < states.Length; i++ ) output[output.Length - 5 + i] = checked((byte)states[i]);
	}
}
