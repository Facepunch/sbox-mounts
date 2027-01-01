using System.Buffers.Binary;

namespace UnrealEngine5;

internal sealed partial class Kraken
{
	static void DecodeHuffman( ReadOnlySpan<byte> data, Span<byte> target, bool split )
	{
		var bits = new Bits( data );
		Span<int> lengths = stackalloc int[256];
		Span<byte> symbols = stackalloc byte[256];
		int count;
		if ( bits.Read( 1 ) == 1 )
		{
			Check( bits.Read( 1 ) == 0 );
			int rice = bits.Read( 2 );
			count = bits.Read( 8 ) + 1;
			ReadAlphabet( ref bits, symbols[..count], lengths, rice );
			int predictor = 30;
			for ( int i = 0; i < count; i++ )
			{
				int delta = Signed( lengths[i] );
				lengths[i] = 1 + (predictor >> 2) + delta;
				predictor += delta;
			}
		}
		else if ( bits.Read( 1 ) == 0 )
		{
			count = bits.Read( 8 );
			if ( count == 1 )
			{
				target.Fill( (byte)bits.Read( 8 ) );
				return;
			}

			int width = bits.Read( 3 );
			for ( int i = 0; i < count; i++ )
			{
				symbols[i] = (byte)bits.Read( 8 );
				lengths[i] = bits.Read( width ) + 1;
			}
		}
		else
		{
			int rice = bits.Read( 2 );
			int start = bits.Read( 1 ) == 0 ? bits.Gamma( 1 ) + 1 : 0;
			int average = 32;
			count = 0;
			while ( start < 256 )
			{
				int run = bits.Gamma( 1 ) + 1;
				Check( start + run <= 256 );
				for ( int i = 0; i < run; i++ )
				{
					int value = (bits.Unary() << rice) | bits.Read( rice );
					int length = ((average + 2) >> 2) + Signed( value );
					average = length + ((3 * average + 2) >> 2);
					symbols[count] = (byte)start++;
					lengths[count++] = length;
				}
				if ( start != 256 ) start += bits.Gamma( 1 ) + 1;
			}
			Check( start == 256 );
		}

		// Canonical codes, in symbol order within each length. Reverse the
		// prefix once per symbol so the three streams can index by low bits.
		Span<ushort> table = stackalloc ushort[2048];
		int code = 0;
		for ( int width = 1; width <= 11; width++ )
		{
			for ( int i = 0; i < count; i++ )
			{
				if ( lengths[i] != width ) continue;
				int prefix = 0;
				for ( int j = 0; j < width; j++ ) prefix = (prefix << 1) | ((code >> j) & 1);
				for ( int j = prefix; j < table.Length; j += 1 << width )
					table[j] = (ushort)((width << 8) | symbols[i]);
				code++;
			}
			code <<= 1;
		}
		Check( code == 4096 );
		data = data[bits.Used..];
		if ( split )
		{
			int bytes = BinaryPrimitives.ReadUInt16LittleEndian( data ) | (data[2] << 16);
			int first = (target.Length + 1) / 2;
			ReadHuffmanStreams( data.Slice( 3, bytes ), target[..first], table );
			data = data[(3 + bytes)..];
			target = target[first..];
		}
		ReadHuffmanStreams( data, target, table );
	}

	static void ReadHuffmanStreams( ReadOnlySpan<byte> data, Span<byte> output, ReadOnlySpan<ushort> table )
	{
		int size = BinaryPrimitives.ReadUInt16LittleEndian( data );
		data = data[2..];
		var left = new Bits( data[..size] );
		var right = new Bits( data[size..], reverse: true );
		var middle = new Bits( data[size..] );
		for ( int i = 0; i < output.Length; i++ )
		{
			ref var stream = ref (i % 3 == 0 ? ref left : ref (i % 3 == 1 ? ref right : ref middle));
			int entry = table[stream.PeekLow()];
			output[i] = (byte)entry;
			stream.Consume( entry >> 8 );
		}
		Check( left.Used == size && right.Used + middle.Used == data.Length - size );
	}
}
