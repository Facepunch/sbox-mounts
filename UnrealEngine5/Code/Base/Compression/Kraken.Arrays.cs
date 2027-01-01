using System.Buffers.Binary;

namespace UnrealEngine5;

internal sealed partial class Kraken
{
	static ReadOnlySpan<byte> Unpack( ref ReadOnlySpan<byte> input, ref Span<byte> scratch )
	{
		int size = ReadArray( ref input, scratch );
		var data = scratch[..size];
		scratch = scratch[size..];
		return data;
	}

	// Arrays have either a compact 10-bit length and delta or two 18-bit lengths.
	static int ReadArray( ref ReadOnlySpan<byte> input, Span<byte> output, int depth = 0 )
	{
		Check( depth < 8 );
		int kind = (input[0] >> 4) & 7;
		bool compact = input[0] >= 128;
		int size, packed;
		if ( kind == 0 )
		{
			size = compact ? BinaryPrimitives.ReadUInt16BigEndian( input ) & 4095 : UInt24( input );
			packed = size;
			input = input[(compact ? 2 : 3)..];
		}
		else if ( compact )
		{
			int header = UInt24( input );
			packed = header & 1023;
			size = packed + ((header >> 10) & 1023) + 1;
			input = input[3..];
		}
		else
		{
			size = ((UInt24( input ) >> 2) & 0x3ffff) + 1;
			packed = UInt24( input[2..] ) & 0x3ffff;
			input = input[5..];
		}

		Check( packed <= input.Length && size <= output.Length && size <= BlockSize );
		var data = input[..packed];
		input = input[packed..];
		var target = output[..size];
		switch ( kind )
		{
			case 0: data.CopyTo( target ); break;
			case 1: DecodeAns( data, target ); break;
			case 2:
			case 4: DecodeHuffman( data, target, kind == 4 ); break;
			case 3: DecodeRuns( data, target, depth ); break;
			case 5:
				int parts = data[0];
				Check( parts is >= 2 and < 128 );
				data = data[1..];
				for ( int i = 0; i < parts; i++ )
					target = target[ReadArray( ref data, target, depth + 1 )..];
				Check( data.IsEmpty && target.IsEmpty );
				break;
			default: throw new InvalidDataException( "Unknown Kraken array type." );
		}

		return size;
	}

	static void DecodeRuns( ReadOnlySpan<byte> data, Span<byte> target, int depth )
	{
		if ( data.Length == 1 )
		{
			target.Fill( data[0] );
			return;
		}

		if ( data[0] == 0 ) data = data[1..];
		else
		{
			// The command stream can itself start with an entropy-coded array.
			var buffer = new byte[target.Length + data.Length];
			int count = ReadArray( ref data, buffer, depth + 1 );
			data.CopyTo( buffer.AsSpan( count ) );
			data = buffer.AsSpan( 0, count + data.Length );
		}

		byte fill = 0;
		while ( !data.IsEmpty )
		{
			int code = data[^1];
			data = data[..^1];
			if ( code == 1 )
			{
				fill = data[0];
				data = data[1..];
				continue;
			}

			int copy, repeat;
			if ( code is 0 or >= 48 )
			{
				copy = 15 - (code & 15);
				repeat = code >> 4;
			}
			else
			{
				int word = (code << 8) + data[^1];
				data = data[..^1];
				(copy, repeat) = code switch
				{
					< 9 => ((word - 511) * 64, 0),
					< 16 => (0, (word - 2303) * 128),
					_ => (word & 63, (word >> 6) - 64)
				};
			}

			data[..copy].CopyTo( target );
			data = data[copy..];
			target.Slice( copy, repeat ).Fill( fill );
			target = target[(copy + repeat)..];
		}
		Check( target.IsEmpty );
	}
}
