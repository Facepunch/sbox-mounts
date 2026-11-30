namespace DungeonKeeper2;

/// <summary>
/// EA's RefPack, an LZ77 variant that Bullfrog used for the compressed entries of its WAD archives.
/// </summary>
static class RefPack
{
	public static byte[] Decompress( ReadOnlySpan<byte> source )
	{
		if ( source.Length < 5 || (source[0] & 0xFE) != 0x10 || source[1] != 0xFB )
			throw new InvalidDataException( "Not a RefPack stream" );

		// The flag bit says the compressed size is stored ahead of the decompressed one
		int read = (source[0] & 1) != 0 ? 5 : 2;
		int size = (source[read] << 16) | (source[read + 1] << 8) | source[read + 2];
		read += 3;

		var output = new byte[size];
		int written = 0;

		while ( true )
		{
			int control = source[read++];
			int literals;
			int length = 0;
			int distance = 0;

			if ( control < 0x80 )
			{
				int b1 = source[read++];
				literals = control & 3;
				length = ((control & 0x1C) >> 2) + 3;
				distance = ((control & 0x60) << 3) + b1 + 1;
			}
			else if ( control < 0xC0 )
			{
				int b1 = source[read++];
				int b2 = source[read++];
				literals = b1 >> 6;
				length = (control & 0x3F) + 4;
				distance = ((b1 & 0x3F) << 8) + b2 + 1;
			}
			else if ( control < 0xE0 )
			{
				int b1 = source[read++];
				int b2 = source[read++];
				int b3 = source[read++];
				literals = control & 3;
				length = ((control & 0x0C) << 6) + b3 + 5;
				distance = ((control & 0x10) << 12) + (b1 << 8) + b2 + 1;
			}
			else if ( control < 0xFC )
			{
				literals = ((control & 0x1F) << 2) + 4;
			}
			else
			{
				// The last few literals end the stream
				literals = control & 3;
				source.Slice( read, literals ).CopyTo( output.AsSpan( written ) );
				written += literals;
				break;
			}

			source.Slice( read, literals ).CopyTo( output.AsSpan( written ) );
			read += literals;
			written += literals;

			if ( distance > written )
				throw new InvalidDataException( "RefPack copy reaches before the start of the output" );

			// The copy may overlap what it writes, so it goes a byte at a time
			for ( int i = 0; i < length; i++, written++ )
				output[written] = output[written - distance];
		}

		if ( written != size )
			throw new InvalidDataException( "RefPack stream ended early" );

		return output;
	}
}
