using System.Buffers.Binary;

namespace UnrealEngine5;

/// <summary>Independent Kraken blocks as stored in Unreal Pak files. Scratch space is reused between blocks.</summary>
internal sealed partial class Kraken
{
	const int BlockSize = 65536;
	readonly byte[] scratch = new byte[BlockSize * 3];
	readonly int[] distances = new int[BlockSize / 2];

	public void Decode( ReadOnlySpan<byte> input, Span<byte> output )
	{
		Check( input.Length >= 2 && (input[0] & 0xbf) == 0x8c && input[1] == 6 && output.Length <= BlockSize );
		input = input[2..];
		if ( input.Length == output.Length && input.Length > 0 )
		{
			input.CopyTo( output );
			return;
		}

		int header = UInt24( input );
		input = input[3..];
		if ( header == 0x7ffff && input.Length == 1 )
		{
			output.Fill( input[0] );
			return;
		}

		Check( (header & 0x3ffff) + 1 == input.Length );
		if ( input[0] < 128 )
		{
			Check( ReadArray( ref input, output ) == output.Length && input.IsEmpty );
			return;
		}

		int chunk = UInt24( input );
		int mode = (chunk >> 19) & 15;
		input = input[3..];
		Check( (chunk & 0x7ffff) == input.Length && mode <= 1 );
		if ( input.Length == output.Length )
		{
			input.CopyTo( output );
			return;
		}

		input[..8].CopyTo( output );
		input = input[8..];
		Check( input[0] < 128 );
		var space = scratch.AsSpan();
		var literals = Unpack( ref input, ref space );
		var commands = Unpack( ref input, ref space );
		int scale = 0;
		if ( input[0] >= 128 )
		{
			scale = input[0] - 127;
			input = input[1..];
		}

		var offsets = Unpack( ref input, ref space );
		var low = scale > 1 ? Unpack( ref input, ref space ) : default;
		var lengths = Unpack( ref input, ref space );
		Check( scale <= 1 || low.Length == offsets.Length );

		// Extra bits alternate between the front and back of the same payload.
		var front = new Bits( input );
		var back = new Bits( input, reverse: true );
		int excess = back.Gamma( 0 );
		Check( excess <= BlockSize / 256 && offsets.Length <= distances.Length );
		for ( int i = 0; i < offsets.Length; i++ )
		{
			ref var bits = ref ((i & 1) == 0 ? ref front : ref back);
			int code = offsets[i];
			if ( scale == 0 )
			{
				Check( code < 0xf0 );
				distances[i] = (bits.Implicit( 4 + (code >> 4) ) << 4) + (code & 15) - 248;
			}
			else
			{
				int size = code >> 3;
				Check( size <= 13 );
				int units = ((8 + (code & 7)) << size) + bits.Read( size ) - 8;
				distances[i] = units * scale + (scale > 1 ? low[i] : 0);
			}
		}

		Span<int> extended = stackalloc int[excess];
		for ( int i = 0; i < extended.Length; i++ )
			extended[i] = (i & 1) == 0 ? front.Gamma( 6 ) : back.Gamma( 6 );
		Check( front.Used + back.Used == input.Length );

		int position = 8, distance = 8, second = 8, third = 8, next = 0;
		foreach ( byte command in commands )
		{
			int count = command & 3;
			if ( count == 3 ) count = Length( ref lengths, ref extended );
			CopyLiterals( output, ref position, ref literals, count, mode == 0 ? distance : 0 );

			// The high two bits select a recent distance or introduce a new one.
			switch ( command >> 6 )
			{
				case 1: (distance, second) = (second, distance); break;
				case 2: (distance, second, third) = (third, distance, second); break;
				case 3:
					Check( next < offsets.Length );
					(distance, second, third) = (distances[next++], distance, second);
					break;
			}

			int match = (command >> 2) & 15;
			match = match == 15 ? 14 + Length( ref lengths, ref extended ) : match + 2;
			Check( distance > 0 && distance <= position && match <= output.Length - position );
			// Overlapping matches repeat the bytes just written.
			int start = position - distance;
			for ( int i = 0; i < match; i++ ) output[position++] = output[start + i];
		}

		Check( next == offsets.Length && lengths.IsEmpty && extended.IsEmpty && literals.Length == output.Length - position );
		CopyLiterals( output, ref position, ref literals, literals.Length, mode == 0 ? distance : 0 );
	}

	static void CopyLiterals( Span<byte> output, ref int position, ref ReadOnlySpan<byte> literals, int count, int predictor )
	{
		var target = output.Slice( position, count );
		if ( predictor == 0 ) literals[..count].CopyTo( target );
		else
		{
			for ( int i = 0; i < count; i++ )
				target[i] = unchecked((byte)(literals[i] + output[position + i - predictor]));
		}
		position += count;
		literals = literals[count..];
	}

	static int Length( ref ReadOnlySpan<byte> lengths, ref Span<int> extended )
	{
		int value = lengths[0] + 3;
		lengths = lengths[1..];
		if ( value != 258 ) return value;
		value += extended[0];
		extended = extended[1..];
		return value;
	}

	static int UInt24( ReadOnlySpan<byte> bytes ) => (BinaryPrimitives.ReadUInt16BigEndian( bytes ) << 8) | bytes[2];

	static void Check( bool valid )
	{
		if ( !valid ) throw new InvalidDataException( "Invalid Kraken block." );
	}
}
