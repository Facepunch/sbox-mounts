using System;

namespace EvolutionEngine.Compression;

/// <summary>Decodes the Kraken, Mermaid and Leviathan block formats. Ported from lztans, see ThirdPartyNotices.txt.</summary>
internal static partial class LzDecoder
{
	const int BlockSize = 1 << 18;
	const int ChunkSize = 1 << 17;

	/// <summary>Fills <paramref name="dst"/>, whose length must be the decompressed size.</summary>
	/// <returns>The number of input bytes used.</returns>
	public static int Decode( ReadOnlySpan<byte> src, Span<byte> dst )
	{
		try
		{
			return DecodeBlocks( src, dst );
		}
		catch ( Exception e ) when ( e is ArgumentException or IndexOutOfRangeException )
		{
			throw new InvalidDataException( "Compressed data refers outside its bounds", e );
		}
	}

	static int DecodeBlocks( ReadOnlySpan<byte> src, Span<byte> dst )
	{
		int inputSize = src.Length;
		int windowStart = 0;
		for ( int position = 0; position < dst.Length; position += BlockSize )
		{
			int size = Math.Min( BlockSize, dst.Length - position );
			int flags = src[0], codec = src[1];
			src = src[2..];
			if ( (flags & 0x3F) != 0x0C ) throw Entropy.Corrupt( "bad block header" );
			if ( codec is not (6 or 10 or 12) ) throw Entropy.Corrupt( $"unsupported codec {codec}" );
			if ( (flags & 0x80) != 0 ) windowStart = position;
			var block = dst.Slice( position, size );
			if ( (flags & 0x40) != 0 )
			{
				src[..size].CopyTo( block );
				src = src[size..];
				continue;
			}

			int header = src[0] << 16 | src[1] << 8 | src[2];
			src = src[3..];
			int packed = (header & 0x3FFFF) + 1;
			if ( packed <= 0x3FFFF )
			{
				DecodeChunks( src[..packed], codec, dst[windowStart..(position + size)], position - windowStart );
				src = src[packed..];
			}
			else
			{
				if ( header >> 18 != 1 ) throw Entropy.Corrupt( "bad block size" );
				block.Fill( src[0] );
				src = src[1..];
			}
		}
		return inputSize - src.Length;
	}

	static void DecodeChunks( ReadOnlySpan<byte> src, int codec, Span<byte> window, int position )
	{
		int work = 0;
		while ( position < window.Length )
		{
			int size = Math.Min( ChunkSize, window.Length - position );
			int header = src[0] << 16 | src[1] << 8 | src[2];
			if ( header < 0x800000 )
			{
				var literals = Entropy.Read( ref src, size, ref work );
				if ( literals.Length != size ) throw Entropy.Corrupt( "wrong literal chunk size" );
				literals.CopyTo( window[position..] );
				position += size;
				continue;
			}

			int mode = header >> 19 & 15, packed = header & 0x7FFFF;
			var body = src.Slice( 3, packed );
			src = src[(3 + packed)..];
			if ( packed >= size )
			{
				if ( packed != size || mode != 0 ) throw Entropy.Corrupt( "bad chunk header" );
				body.CopyTo( window[position..] );
				position += size;
				continue;
			}

			var output = new LzOutput( window[..(position + size)], position );
			// The window has nothing to refer to yet, so it starts with eight plain bytes.
			if ( position == 0 ) output.CopyRaw( ref body, 8 );
			if ( codec == 6 ) DecodeKraken( body, mode, ref output, size, ref work );
			else if ( codec == 10 ) DecodeMermaid( body, mode, ref output, size, ref work );
			else DecodeLeviathan( body, mode, ref output, size, ref work );
			position += size;
		}
		if ( !src.IsEmpty ) throw Entropy.Corrupt( "block not fully used" );
	}

	/// <summary>The window up to the end of the chunk, with the write position.</summary>
	ref struct LzOutput( Span<byte> window, int position )
	{
		readonly Span<byte> _window = window;

		/// <summary>Where the chunk starts.</summary>
		public readonly int Start = position;
		public int Position = position;
		public readonly int Left => _window.Length - Position;
		public readonly byte Previous => _window[Position - 1];

		public void Write( byte value ) => _window[Position++] = value;

		public void WriteDelta( byte value, int distance )
		{
			_window[Position] = (byte)(value + _window[Position - distance]);
			Position++;
		}

		public void CopyRaw( scoped ref ReadOnlySpan<byte> literals, int count )
		{
			literals[..count].CopyTo( _window[Position..] );
			literals = literals[count..];
			Position += count;
		}

		/// <summary>Adds literals to the bytes one match distance back.</summary>
		public void CopyDelta( scoped ref ReadOnlySpan<byte> literals, int count, int distance )
		{
			if ( count == 0 ) return;
			CheckDistance( count, distance );
			var target = _window.Slice( Position, count );
			var previous = _window.Slice( Position - distance, count );
			for ( int i = 0; i < target.Length; i++ ) target[i] = (byte)(literals[i] + previous[i]);
			literals = literals[count..];
			Position += count;
		}

		public void CopyMatch( int distance, int length )
		{
			CheckDistance( length, distance );
			var target = _window.Slice( Position, length );
			var source = _window.Slice( Position - distance, length );
			if ( distance >= length ) source.CopyTo( target );
			else for ( int i = 0; i < target.Length; i++ ) target[i] = source[i];
			Position += length;
		}

		public static void CheckDistance( int count, int distance )
		{
			if ( distance == 0 || distance < 8 && count > distance ) throw Entropy.Corrupt( "bad match distance" );
		}
	}

	/// <summary>The offset codes and length codes of Kraken and Leviathan chunks.</summary>
	ref struct SideCodes
	{
		public ReadOnlySpan<byte> Offsets;
		public ReadOnlySpan<byte> LowOffsets;
		public ReadOnlySpan<byte> Lengths;
		public int Scale;

		public SideCodes( scoped ref ReadOnlySpan<byte> src, int maxOffsets, int maxLengths, scoped ref int work )
		{
			if ( src[0] >= 0x80 )
			{
				Scale = src[0] - 127;
				src = src[1..];
			}
			Offsets = Entropy.Read( ref src, maxOffsets, ref work );
			if ( Scale >= 2 )
			{
				LowOffsets = Entropy.Read( ref src, maxOffsets, ref work );
				if ( LowOffsets.Length != Offsets.Length ) throw Entropy.Corrupt( "offset count mismatch" );
			}
			Lengths = Entropy.Read( ref src, maxLengths, ref work );
		}

		/// <summary>Combines the codes with the extra bits at the end of the chunk, which are read from both ends in turns.</summary>
		public readonly void Resolve( ReadOnlySpan<byte> bits, out int[] offsets, out int[] lengths )
		{
			var forward = new MsbReader( bits );
			var backward = new MsbReader( bits, true );
			var longLengths = new int[ReadLongLengthCount( ref backward )];

			offsets = new int[Offsets.Length];
			for ( int i = 0; i < offsets.Length; i++ )
				offsets[i] = (i & 1) == 0 ? ReadOffset( ref forward, i ) : ReadOffset( ref backward, i );
			for ( int i = 0; i < longLengths.Length; i++ )
				longLengths[i] = (i & 1) == 0 ? ReadLongLength( ref forward ) : ReadLongLength( ref backward );
			if ( forward.Overrun || backward.Overrun || forward.BytesUsed + backward.BytesUsed != bits.Length ) throw Entropy.Corrupt( "offset bits not fully used" );

			int next = 0;
			lengths = new int[Lengths.Length];
			for ( int i = 0; i < lengths.Length; i++ )
				lengths[i] = Lengths[i] + 3 + (Lengths[i] == 255 ? longLengths[next++] : 0);
			if ( next != longLengths.Length ) throw Entropy.Corrupt( "unused lengths" );
		}

		readonly int ReadOffset( ref MsbReader reader, int index )
		{
			int code = Offsets[index];
			if ( Scale == 0 )
			{
				if ( code < 0xF0 )
				{
					int count = (code >> 4) + 4;
					return ((1 << count) + (int)reader.Read( count ) << 4) + (code & 15) - 248;
				}
				int high = (1 << code - 0xEC) + (int)reader.Read( code - 0xEC );
				return checked(8322816 + (high << 12) + (int)reader.Read( 12 ));
			}
			int bits = code >> 3;
			if ( bits > 26 ) throw Entropy.Corrupt( "offset too large" );
			int offset = (8 + (code & 7) << bits | (int)reader.Read( bits )) - 8;
			return Scale == 1 ? offset : checked(offset * Scale + LowOffsets[index]);
		}

		static int ReadLongLengthCount( ref MsbReader reader )
		{
			int zeros = reader.LeadingZeros();
			if ( zeros > 10 ) throw Entropy.Corrupt( "too many lengths" );
			reader.Consume( zeros );
			int count = (int)reader.Read( zeros + 1 ) - 1;
			return count <= 512 ? count : throw Entropy.Corrupt( "too many lengths" );
		}

		static int ReadLongLength( ref MsbReader reader )
		{
			int zeros = reader.LeadingZeros();
			if ( zeros > 12 ) throw Entropy.Corrupt( "length too large" );
			reader.Consume( zeros );
			return (int)reader.Read( zeros + 7 ) - 64;
		}
	}
}
