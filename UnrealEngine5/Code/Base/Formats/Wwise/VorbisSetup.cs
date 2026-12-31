namespace UnrealEngine5.Wwise;

/// <summary>Rebuild a Vorbis setup packet from Wwise's compact, LSB-first stream.
/// Layout follows ww2ogg (see VorbisBooks.cs).</summary>
internal ref struct VorbisSetup( ReadOnlySpan<byte> source, Span<byte> output )
{
	readonly ReadOnlySpan<byte> source = source;
	readonly Span<byte> output = output;
	int inputBit, outputBit;

	public int Write( int channels, out int modeBits, out ulong longModes )
	{
		"\x05vorbis"u8.CopyTo( output );
		outputBit = 56;
		int books = Copy( 8 ) + 1;
		for ( int i = 0; i < books; i++ )
		{
			var book = VorbisBooks.Get( Read( 10 ), out int bits );
			foreach ( byte value in book )
			{
				Put( value, Math.Min( 8, bits ) );
				bits -= 8;
			}
		}

		Put( 0, 22 ); // One zero-valued time transform
		int floors = Copy( 6 ) + 1;
		for ( int i = 0; i < floors; i++ ) Floor();
		int residues = Copy( 6 ) + 1;
		for ( int i = 0; i < residues; i++ ) Residue();
		int mappings = Copy( 6 ) + 1;
		for ( int i = 0; i < mappings; i++ ) Mapping( channels );

		int modes = Copy( 6 ) + 1;
		modeBits = BitWidth( modes - 1 );
		longModes = 0;
		for ( int i = 0; i < modes; i++ )
		{
			if ( Copy( 1 ) != 0 ) longModes |= 1UL << i;
			Put( 0, 32 ); // Window and transform type
			if ( Copy( 8 ) >= mappings ) throw new InvalidDataException( "Invalid Vorbis mode." );
		}
		if ( (inputBit + 7) / 8 != source.Length ) throw new InvalidDataException( "Invalid Vorbis setup length." );
		Put( 1, 1 );
		return (outputBit + 7) / 8;
	}

	void Floor()
	{
		Put( 1, 16 );
		int count = Copy( 5 ), classes = 0;
		Span<int> partitions = stackalloc int[31];
		Span<int> dimensions = stackalloc int[16];
		for ( int i = 0; i < count; i++ )
		{
			partitions[i] = Copy( 4 );
			classes = Math.Max( classes, partitions[i] + 1 );
		}

		for ( int i = 0; i < classes; i++ )
		{
			dimensions[i] = Copy( 3 ) + 1;
			int subclasses = Copy( 2 );
			if ( subclasses > 0 ) Copy( 8 );
			for ( int j = 0; j < 1 << subclasses; j++ ) Copy( 8 );
		}
		Copy( 2 );
		int width = Copy( 4 );
		for ( int i = 0; i < count; i++ )
			for ( int j = 0; j < dimensions[partitions[i]]; j++ ) Copy( width );
	}

	void Residue()
	{
		Put( Read( 2 ), 16 );
		for ( int i = 0; i < 3; i++ ) Copy( 24 );
		int count = Copy( 6 ) + 1;
		Copy( 8 );
		int books = 0;
		for ( int i = 0; i < count; i++ )
		{
			int mask = Copy( 3 );
			if ( Copy( 1 ) != 0 ) mask |= Copy( 5 ) << 3;
			for ( ; mask != 0; mask >>= 1 ) books += mask & 1;
		}
		for ( int i = 0; i < books; i++ ) Copy( 8 );
	}

	void Mapping( int channels )
	{
		Put( 0, 16 );
		int submaps = Copy( 1 ) == 0 ? 1 : Copy( 4 ) + 1;
		if ( Copy( 1 ) != 0 )
		{
			int pairs = Copy( 8 ) + 1;
			for ( int i = 0; i < pairs; i++ ) Copy( 2 * BitWidth( channels - 1 ) );
		}
		Copy( 2 );
		if ( submaps > 1 )
			for ( int i = 0; i < channels; i++ ) Copy( 4 );
		for ( int i = 0; i < submaps; i++ ) Copy( 24 );
	}

	static int BitWidth( int value )
	{
		int bits = 0;
		for ( ; value > 0; value >>= 1 ) bits++;
		return bits;
	}

	int Copy( int bits )
	{
		int value = Read( bits );
		Put( value, bits );
		return value;
	}

	int Read( int bits )
	{
		int value = 0;
		for ( int i = 0; i < bits; i++, inputBit++ )
			value |= ((source[inputBit >> 3] >> (inputBit & 7)) & 1) << i;
		return value;
	}

	void Put( int value, int bits )
	{
		while ( bits > 0 )
		{
			int shift = outputBit & 7, n = Math.Min( 8 - shift, bits );
			output[outputBit >> 3] |= (byte)(value << shift);
			outputBit += n;
			value >>= n;
			bits -= n;
		}
	}
}
