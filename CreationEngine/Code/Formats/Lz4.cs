using System.Buffers.Binary;

namespace CreationEngine.Formats;

static class Lz4
{
	const uint FrameMagic = 0x184D2204;
	const int MinMatch = 4;

	/// <summary>
	/// Decode an LZ4 frame until either the output is full or the input runs out, so part of a frame can be decoded.
	/// </summary>
	/// <returns>The number of bytes written.</returns>
	public static int DecodeFrame( ReadOnlySpan<byte> input, Span<byte> output )
	{
		if ( input.Length < 7 || BinaryPrimitives.ReadUInt32LittleEndian( input ) != FrameMagic )
			throw new InvalidDataException( "Not an LZ4 frame." );

		int descriptor = input[4];
		bool blockChecksum = (descriptor & 0x10) != 0;
		int position = 7; // magic, flags, block size and header checksum
		if ( (descriptor & 0x08) != 0 ) position += 8; // content size
		if ( (descriptor & 0x01) != 0 ) position += 4; // dictionary id

		int written = 0;
		while ( position + 4 <= input.Length && written < output.Length )
		{
			uint header = BinaryPrimitives.ReadUInt32LittleEndian( input[position..] );
			position += 4;
			if ( header == 0 )
				break;

			int size = (int)(header & 0x7FFFFFFF);
			var block = input.Slice( position, Math.Min( size, input.Length - position ) );
			if ( (header & 0x80000000) != 0 )
			{
				int count = Math.Min( block.Length, output.Length - written );
				block[..count].CopyTo( output[written..] );
				written += count;
			}
			else
			{
				written = DecodeBlock( block, output, written );
			}

			if ( block.Length < size )
				break;
			position += size + (blockChecksum ? 4 : 0);
		}
		return written;
	}

	// Matches may reach back into earlier blocks, so blocks share the one output.
	static int DecodeBlock( ReadOnlySpan<byte> input, Span<byte> output, int written )
	{
		int position = 0;
		while ( position < input.Length )
		{
			int token = input[position++];
			int literals = token >> 4;
			if ( literals == 15 && !ReadLength( input, ref position, ref literals ) )
				break;

			int count = Math.Min( literals, Math.Min( input.Length - position, output.Length - written ) );
			input.Slice( position, count ).CopyTo( output[written..] );
			written += count;
			position += literals;
			if ( count < literals || written == output.Length || position + 2 > input.Length )
				break;

			int distance = BinaryPrimitives.ReadUInt16LittleEndian( input[position..] );
			position += 2;
			if ( distance == 0 || distance > written )
				throw new InvalidDataException( "LZ4 match is outside the decoded data." );

			int length = token & 15;
			if ( length == 15 && !ReadLength( input, ref position, ref length ) )
				break;
			length = Math.Min( length + MinMatch, output.Length - written );

			if ( distance >= length )
			{
				output.Slice( written - distance, length ).CopyTo( output[written..] );
				written += length;
			}
			else
			{
				for ( int i = 0; i < length; i++, written++ )
					output[written] = output[written - distance];
			}
		}
		return written;
	}

	static bool ReadLength( ReadOnlySpan<byte> input, ref int position, ref int length )
	{
		while ( position < input.Length )
		{
			byte value = input[position++];
			length += value;
			if ( value != 255 )
				return true;
		}
		return false;
	}
}
