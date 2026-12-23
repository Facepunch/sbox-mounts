using System.Numerics;

namespace Marathon.Tiger;

/// <summary>
/// Unpacks Kraken blocks. Can be called from many threads at once.
/// </summary>
public sealed class KrakenPool : IBlockDecompressor
{
	readonly Stack<KrakenDecoder> idle = new();

	/// <summary>
	/// Fills the whole output from one compressed block.
	/// Returns the number of bytes written, or -1 if the input is damaged.
	/// </summary>
	public int Decompress( ReadOnlySpan<byte> input, Span<byte> output )
	{
		KrakenDecoder decoder = null;

		lock ( idle )
		{
			if ( idle.Count > 0 )
				decoder = idle.Pop();
		}

		decoder ??= new KrakenDecoder();
		bool complete = decoder.DecodeBlock( input, output );

		lock ( idle )
		{
			idle.Push( decoder );
		}

		return complete ? output.Length : -1;
	}
}

/// <summary>
/// The working memory for one block at a time, and the steps from block down to matches.
/// </summary>
sealed class KrakenDecoder
{
	const int SegmentSize = 0x40000;
	const int ChunkSize = 0x20000;

	// Every command makes at least 2 bytes, and takes at most one distance and two lengths.
	const int MaxCommands = ChunkSize / 2;
	const int MaxLengths = ChunkSize;
	const int MaxLongLengths = 512;

	// Short copies move whole words, so they may read this far past the last literal.
	const int Padding = 16;

	const int StartDistance = 8;

	readonly byte[] literals = new byte[ChunkSize + Padding];
	readonly byte[] commands = new byte[MaxCommands];
	readonly byte[] distanceCodes = new byte[MaxCommands];
	readonly byte[] lengthCodes = new byte[MaxLengths];
	readonly int[] distances = new int[MaxCommands];
	readonly int[] lengths = new int[MaxLengths];
	readonly int[] longLengths = new int[MaxLongLengths];
	readonly ByteArrayDecoder arrays = new();

	public bool DecodeBlock( ReadOnlySpan<byte> input, Span<byte> output )
	{
		int read = 0;

		int size;

		for ( int start = 0; start < output.Length; start += size )
		{
			size = Math.Min( SegmentSize, output.Length - start );
			int used = DecodeSegment( input.Slice( read ), output, start, size );
			if ( used < 0 )
				return false;

			read += used;
		}

		return read == input.Length;
	}

	/// <summary>
	/// Returns the number of input bytes the segment took, or -1.
	/// </summary>
	int DecodeSegment( ReadOnlySpan<byte> input, Span<byte> output, int start, int size )
	{
		if ( input.Length < 2 || (input[0] & 0x3F) != 0x0C )
			return -1;

		Span<byte> target = output.Slice( start, size );

		bool stored = (input[0] & 0x40) != 0;
		if ( stored )
			return CopyStored( input, 2, target );

		bool hasChecksum = (input[1] & 0x80) != 0;
		if ( (input[1] & 0x7F) != 6 || input.Length < 5 )
			return -1;

		int header = Bits.BigEndian24( input.Slice( 2 ) );
		int read = 5;

		if ( (header & 0x3FFFF) == 0x3FFFF )
		{
			if ( header >> 18 != 1 || input.Length < 6 )
				return -1;

			target.Fill( input[5] );
			return 6;
		}

		if ( hasChecksum )
			read += 3;

		int packedSize = (header & 0x3FFFF) + 1;
		if ( packedSize > size || packedSize > input.Length - read )
			return -1;

		if ( packedSize == size )
			return CopyStored( input, read, target );

		return DecodeChunks( input.Slice( read, packedSize ), output, start, size ) ? read + packedSize : -1;
	}

	static int CopyStored( ReadOnlySpan<byte> input, int read, Span<byte> target )
	{
		if ( input.Length - read < target.Length )
			return -1;

		input.Slice( read, target.Length ).CopyTo( target );
		return read + target.Length;
	}

	bool DecodeChunks( ReadOnlySpan<byte> input, Span<byte> output, int start, int size )
	{
		int end = start + size;

		for ( int at = start; at < end; at += ChunkSize )
		{
			int chunkSize = Math.Min( ChunkSize, end - at );
			if ( input.Length < 3 )
				return false;

			int header = Bits.BigEndian24( input );
			int used;

			if ( (header & 0x800000) == 0 )
			{
				used = arrays.Decode( input, output.Slice( at, chunkSize ), out int decodedSize );
				if ( used < 0 || decodedSize != chunkSize )
					return false;
			}
			else
			{
				int dataSize = header & 0x7FFFF;
				int mode = (header >> 19) & 15;
				if ( dataSize > chunkSize || dataSize > input.Length - 3 )
					return false;

				ReadOnlySpan<byte> data = input.Slice( 3, dataSize );

				if ( dataSize < chunkSize )
				{
					if ( mode > 1 || !DecodeMatches( data, output, at, chunkSize, mode == 0 ) )
						return false;
				}
				else
				{
					if ( mode != 0 )
						return false;

					data.CopyTo( output.Slice( at ) );
				}

				used = 3 + dataSize;
			}

			input = input.Slice( used );
		}

		return input.IsEmpty;
	}

	/// <summary>
	/// Unpacks a chunk made of matches and literals.
	/// </summary>
	bool DecodeMatches( ReadOnlySpan<byte> data, Span<byte> output, int start, int size, bool addLiterals )
	{
		int end = start + size;
		int at = start;

		// Nothing can be copied from before the output, so its first bytes are stored.
		if ( start == 0 )
		{
			if ( data.Length < 8 || size < 8 )
				return false;

			data.Slice( 0, 8 ).CopyTo( output );
			data = data.Slice( 8 );
			at = 8;
		}

		if ( data.IsEmpty || data[0] >= 0x80 )
			return false;

		if ( !TakeArray( ref data, literals.AsSpan( 0, ChunkSize ), out int literalCount ) )
			return false;

		if ( !TakeArray( ref data, commands, out int commandCount ) )
			return false;

		if ( data.IsEmpty || data[0] >= 0x80 )
			return false;

		if ( !TakeArray( ref data, distanceCodes, out int distanceCount ) )
			return false;

		if ( !TakeArray( ref data, lengthCodes, out int lengthCount ) )
			return false;

		if ( !ReadExtraBits( data, distanceCount, lengthCount, end ) )
			return false;

		return RunCommands(
			output, at, end, addLiterals,
			literals.AsSpan( 0, literalCount + Padding ),
			commands.AsSpan( 0, commandCount ),
			distances.AsSpan( 0, distanceCount ),
			lengths.AsSpan( 0, lengthCount ) );
	}

	bool TakeArray( ref ReadOnlySpan<byte> data, Span<byte> target, out int count )
	{
		int used = arrays.Decode( data, target, out count );
		if ( used < 0 )
			return false;

		data = data.Slice( used );
		return true;
	}

	/// <summary>
	/// Works out all distances and lengths of a chunk. The extra bits are two streams over the same
	/// bytes, one from each end, and the values take turns between them.
	/// </summary>
	bool ReadExtraBits( ReadOnlySpan<byte> data, int distanceCount, int lengthCount, int maxDistance )
	{
		// Positions in bits, counted from each stream's own end.
		int front = 0;
		int back = 0;

		ulong word = Bits.PeekBackward( data, back );
		int zeros = BitOperations.LeadingZeroCount( word );
		if ( zeros > 18 )
			return false;

		int longCount = (int)(word >> (63 - 2 * zeros)) - 1;
		back += 2 * zeros + 1;
		if ( longCount > MaxLongLengths )
			return false;

		ReadOnlySpan<byte> codes = distanceCodes.AsSpan( 0, distanceCount );
		Span<int> distanceList = distances.AsSpan( 0, distanceCount );

		for ( int i = 0; i < codes.Length; i++ )
		{
			bool fromFront = (i & 1) == 0;
			word = fromFront ? Bits.PeekForward( data, front ) : Bits.PeekBackward( data, back );

			int code = codes[i];
			int bits;
			long distance;

			// Putting a 1 above the k bits that were read gives 2^k + t.
			ulong marked = (word >> 1) | (1UL << 63);

			if ( code < 0xF0 )
			{
				bits = (code >> 4) + 4;
				distance = ((long)(marked >> (63 - bits)) << 4) + (code & 15) - 248;
			}
			else
			{
				bits = code - 0xF0 + 4 + 12;
				distance = 8322816 + (long)(marked >> (63 - bits));
			}

			if ( distance > maxDistance )
				return false;

			distanceList[i] = (int)distance;

			if ( fromFront )
				front += bits;
			else
				back += bits;
		}

		for ( int i = 0; i < longCount; i++ )
		{
			bool fromFront = (i & 1) == 0;
			word = fromFront ? Bits.PeekForward( data, front ) : Bits.PeekBackward( data, back );

			zeros = BitOperations.LeadingZeroCount( word );
			if ( zeros > 12 )
				return false;

			int bits = 2 * zeros + 7;
			longLengths[i] = (int)(word >> (64 - bits)) - 64;

			if ( fromFront )
				front += bits;
			else
				back += bits;
		}

		if ( Bits.ToBytes( front ) + Bits.ToBytes( back ) != data.Length )
			return false;

		int longUsed = 0;
		ReadOnlySpan<byte> shortLengths = lengthCodes.AsSpan( 0, lengthCount );
		Span<int> lengthList = lengths.AsSpan( 0, lengthCount );

		for ( int i = 0; i < shortLengths.Length; i++ )
		{
			int length = shortLengths[i];

			if ( length == 255 )
			{
				if ( longUsed == longCount )
					return false;

				length += longLengths[longUsed++];
			}

			lengthList[i] = length + 3;
		}

		return longUsed == longCount;
	}

	/// <summary>
	/// Carries out the commands: some literals, then a match, for each. The literals span has padding
	/// at its end.
	/// </summary>
	static bool RunCommands(
		Span<byte> output, int at, int end, bool addLiterals,
		ReadOnlySpan<byte> literals, ReadOnlySpan<byte> commands,
		ReadOnlySpan<int> distances, ReadOnlySpan<int> lengths )
	{
		int literalEnd = literals.Length - Padding;
		int literalAt = 0;
		int distanceAt = 0;
		int lengthAt = 0;

		// The last three distances, latest first. The first is also the current distance.
		int recent0 = StartDistance;
		int recent1 = StartDistance;
		int recent2 = StartDistance;

		for ( int i = 0; i < commands.Length; i++ )
		{
			int command = commands[i];
			int literalCount = command & 3;
			int matchLength = ((command >> 2) & 15) + 2;
			int source = command >> 6;

			if ( literalCount == 3 )
			{
				if ( lengthAt >= lengths.Length )
					return false;

				literalCount = lengths[lengthAt++];
			}

			if ( matchLength == 17 )
			{
				if ( lengthAt >= lengths.Length )
					return false;

				matchLength = 14 + lengths[lengthAt++];
			}

			if ( literalCount > literalEnd - literalAt || literalCount + matchLength > end - at )
				return false;

			// With room to spare, short copies write whole words. What is too much gets overwritten later.
			bool roomy = output.Length - at >= literalCount + matchLength + 16;

			if ( roomy && literalCount <= 8 )
			{
				ulong word = Bits.Read64( literals, literalAt );
				if ( addLiterals )
					word = Bits.AddBytes( word, Bits.Read64( output, at - recent0 ) );

				Bits.Write64( output, at, word );
			}
			else
			{
				CopyLiterals( literals.Slice( literalAt, literalCount ), output, at, recent0, addLiterals );
			}

			literalAt += literalCount;
			at += literalCount;

			// Which distance comes next is hard to predict, so this uses masks and no branches:
			// everything in front of the chosen place moves back by one.
			int next = distanceAt < distances.Length ? distances[distanceAt] : 0;
			distanceAt += (source + 1) >> 2;

			int is0 = (source - 1) >> 31;
			int below2 = (source - 2) >> 31;
			int below3 = (source - 3) >> 31;
			int distance = (recent0 & is0) | (recent1 & below2 & ~is0) | (recent2 & below3 & ~below2) | (next & ~below3);

			recent2 = (recent2 & below2) | (recent1 & ~below2);
			recent1 = (recent1 & is0) | (recent0 & ~is0);
			recent0 = distance;

			// A distance of 0 means the list ran out. All others are at least 8.
			if ( distance > at || distance == 0 )
				return false;

			if ( roomy && matchLength <= 16 )
			{
				Bits.Write64( output, at, Bits.Read64( output, at - distance ) );
				Bits.Write64( output, at + 8, Bits.Read64( output, at + 8 - distance ) );
			}
			else
			{
				CopyMatch( output, at, distance, matchLength );
			}

			at += matchLength;
		}

		if ( literalEnd - literalAt != end - at || distanceAt != distances.Length || lengthAt != lengths.Length )
			return false;

		CopyLiterals( literals.Slice( literalAt, literalEnd - literalAt ), output, at, recent0, addLiterals );
		return true;
	}

	static void CopyLiterals( ReadOnlySpan<byte> source, Span<byte> output, int at, int distance, bool add )
	{
		if ( !add )
		{
			source.CopyTo( output.Slice( at ) );
			return;
		}

		int i = 0;

		// Distances are at least 8, so the 8 bytes that are added are always finished.
		for ( ; i <= source.Length - 8; i += 8 )
			Bits.Write64( output, at + i, Bits.AddBytes( Bits.Read64( source, i ), Bits.Read64( output, at + i - distance ) ) );

		for ( ; i < source.Length; i++ )
			output[at + i] = (byte)(source[i] + output[at + i - distance]);
	}

	static void CopyMatch( Span<byte> output, int at, int distance, int length )
	{
		if ( distance >= length )
		{
			output.Slice( at - distance, length ).CopyTo( output.Slice( at ) );
			return;
		}

		int i = 0;

		for ( ; i <= length - 8; i += 8 )
			Bits.Write64( output, at + i, Bits.Read64( output, at + i - distance ) );

		for ( ; i < length; i++ )
			output[at + i] = output[at + i - distance];
	}
}

/// <summary>
/// Unpacks byte arrays: stored, Huffman coded, or as runs.
/// </summary>
sealed class ByteArrayDecoder
{
	const int TypeStored = 0;
	const int TypeHuffman = 2;
	const int TypeRuns = 3;
	const int TypeHuffmanTwoParts = 4;

	// The buffer of a run array can itself be a run array. The limit keeps bad data from nesting without end.
	const int MaxRunDepth = 4;

	readonly byte[][] runBuffers = new byte[MaxRunDepth][];
	readonly HuffmanDecoder huffman = new();

	/// <summary>
	/// Unpacks the array at the start of the input. Returns how many input bytes it took, or -1 if it's
	/// damaged or doesn't fit the target.
	/// </summary>
	public int Decode( ReadOnlySpan<byte> input, Span<byte> target, out int size )
	{
		return Decode( input, target, 0, out size );
	}

	int Decode( ReadOnlySpan<byte> input, Span<byte> target, int runDepth, out int size )
	{
		if ( !ReadHeader( input, out int type, out int headerSize, out int codedSize, out size ) )
			return -1;

		if ( size > target.Length || codedSize > input.Length - headerSize )
			return -1;

		ReadOnlySpan<byte> coded = input.Slice( headerSize, codedSize );
		target = target.Slice( 0, size );

		bool complete;

		switch ( type )
		{
			case TypeStored:
				coded.CopyTo( target );
				complete = true;
				break;

			case TypeHuffman:
				complete = huffman.Decode( coded, target, false );
				break;

			case TypeHuffmanTwoParts:
				complete = huffman.Decode( coded, target, true );
				break;

			case TypeRuns:
				complete = DecodeRuns( coded, target, runDepth );
				break;

			default:
				complete = false;
				break;
		}

		return complete ? headerSize + codedSize : -1;
	}

	static bool ReadHeader( ReadOnlySpan<byte> input, out int type, out int headerSize, out int codedSize, out int size )
	{
		type = 0;
		headerSize = 0;
		codedSize = 0;
		size = 0;

		if ( input.Length < 2 )
			return false;

		type = (input[0] >> 4) & 7;
		bool isShort = input[0] >= 0x80;

		if ( type == TypeStored && isShort )
		{
			headerSize = 2;
			codedSize = ((input[0] & 15) << 8) | input[1];
			size = codedSize;
			return true;
		}

		if ( input.Length < 3 )
			return false;

		int first = Bits.BigEndian24( input );

		if ( type == TypeStored )
		{
			headerSize = 3;
			codedSize = first;
			size = codedSize;
			return size <= 0x3FFFF;
		}

		if ( isShort )
		{
			headerSize = 3;
			codedSize = first & 0x3FF;
			size = ((first >> 10) & 0x3FF) + codedSize + 1;
			return true;
		}

		if ( input.Length < 5 )
			return false;

		// 36 bits: the size less 1, then the coded size, 18 bits each.
		headerSize = 5;
		size = (((first & 0xFFFFF) >> 2) & 0x3FFFF) + 1;
		codedSize = ((first & 3) << 16) | (input[3] << 8) | input[4];
		return codedSize < size;
	}

	/// <summary>
	/// Literals are taken from the front of a buffer and commands from its back, until they meet.
	/// </summary>
	bool DecodeRuns( ReadOnlySpan<byte> coded, Span<byte> target, int depth )
	{
		if ( coded.IsEmpty )
			return false;

		if ( coded.Length == 1 )
		{
			target.Fill( coded[0] );
			return true;
		}

		if ( coded[0] == 0 )
			return ExpandRuns( coded.Slice( 1 ), target );

		// The front of the buffer is an array of its own, the rest is stored.
		if ( depth == MaxRunDepth || !ReadHeader( coded, out _, out int headerSize, out int innerCodedSize, out int innerSize ) )
			return false;

		int innerEnd = headerSize + innerCodedSize;
		if ( innerEnd > coded.Length )
			return false;

		int bufferSize = innerSize + coded.Length - innerEnd;
		if ( runBuffers[depth] is null || runBuffers[depth].Length < bufferSize )
			runBuffers[depth] = new byte[(int)BitOperations.RoundUpToPowerOf2( (uint)Math.Max( bufferSize, 0x20000 ) )];

		Span<byte> buffer = runBuffers[depth].AsSpan( 0, bufferSize );
		if ( Decode( coded, buffer.Slice( 0, innerSize ), depth + 1, out _ ) < 0 )
			return false;

		coded.Slice( innerEnd ).CopyTo( buffer.Slice( innerSize ) );
		return ExpandRuns( buffer, target );
	}

	static bool ExpandRuns( ReadOnlySpan<byte> buffer, Span<byte> target )
	{
		int front = 0;
		int back = buffer.Length;
		int at = 0;
		byte fill = 0;

		while ( front < back )
		{
			int command = buffer[--back];
			int literalCount = 0;
			int fillCount = 0;

			if ( command == 0 || command >= 0x30 )
			{
				literalCount = 15 - (command & 15);
				fillCount = command >> 4;

				// The usual case. Both copies are at most 15 bytes, so with enough room each can write 16.
				if ( literalCount <= back - front && front <= buffer.Length - 16 && at <= target.Length - 32 )
				{
					buffer.Slice( front, 16 ).CopyTo( target.Slice( at, 16 ) );
					front += literalCount;
					at += literalCount;
					target.Slice( at, 16 ).Fill( fill );
					at += fillCount;
					continue;
				}
			}
			else if ( command == 1 )
			{
				if ( front == back )
					return false;

				fill = buffer[front++];
				continue;
			}
			else
			{
				if ( front == back )
					return false;

				int wide = (command << 8) | buffer[--back];

				if ( command >= 0x10 )
				{
					literalCount = (wide - 0x1000) & 63;
					fillCount = (wide - 0x1000) >> 6;
				}
				else if ( command >= 9 )
				{
					fillCount = (wide - 0x8FF) * 128;
				}
				else
				{
					literalCount = (wide - 511) * 64;
				}
			}

			if ( literalCount > back - front || literalCount + fillCount > target.Length - at )
				return false;

			buffer.Slice( front, literalCount ).CopyTo( target.Slice( at ) );
			front += literalCount;
			at += literalCount;
			target.Slice( at, fillCount ).Fill( fill );
			at += fillCount;
		}

		return at == target.Length;
	}
}

/// <summary>
/// Unpacks Huffman coded bytes.
/// </summary>
sealed class HuffmanDecoder
{
	const int MaxCodeLength = 11;
	const int LookupSize = 1 << MaxCodeLength;

	// The next 11 bits of a stream lead to the symbol (bits 8-15) and its code length (bits 0-7).
	// Shifts by a 64-bit word's own size and above wrap around, so an entry can be used as a shift
	// count directly: bits 4-7 are 0.
	readonly ushort[] lookup = new ushort[LookupSize];

	// The symbols and their code lengths, in the order that breaks ties between codes.
	readonly byte[] symbols = new byte[256];
	readonly byte[] codeLengths = new byte[256];

	// Codes are stored top bit first in streams that are read from the low bit up.
	static readonly ushort[] mirrored = MakeMirrored();

	static ushort[] MakeMirrored()
	{
		var table = new ushort[LookupSize];

		for ( int i = 1; i < LookupSize; i++ )
			table[i] = (ushort)((table[i >> 1] >> 1) | ((i & 1) << (MaxCodeLength - 1)));

		return table;
	}

	public bool Decode( ReadOnlySpan<byte> coded, Span<byte> target, bool twoParts )
	{
		int position = 0;
		int count = ReadCodeTable( coded, ref position );
		int tableSize = Bits.ToBytes( position );

		if ( count == 0 || tableSize > coded.Length )
			return false;

		if ( count == 1 )
		{
			target.Fill( symbols[0] );
			return true;
		}

		if ( !BuildLookup( count ) )
			return false;

		coded = coded.Slice( tableSize );

		if ( !twoParts )
			return DecodePart( coded, target );

		if ( coded.Length < 3 )
			return false;

		int firstSize = coded[0] | (coded[1] << 8) | (coded[2] << 16);
		coded = coded.Slice( 3 );
		if ( firstSize > coded.Length )
			return false;

		int half = (target.Length + 1) / 2;
		return DecodePart( coded.Slice( 0, firstSize ), target.Slice( 0, half ) )
			&& DecodePart( coded.Slice( firstSize ), target.Slice( half ) );
	}

	/// <summary>
	/// Reads the symbols and their code lengths. Returns how many there are, or 0 if the table is damaged.
	/// </summary>
	int ReadCodeTable( ReadOnlySpan<byte> data, ref int position )
	{
		int form = Bits.Take( data, ref position, 2 );

		return form switch
		{
			0 => ReadSymbolList( data, ref position ),
			2 => ReadSymbolRanges( data, ref position ),
			_ => 0
		};
	}

	int ReadSymbolList( ReadOnlySpan<byte> data, ref int position )
	{
		int count = Bits.Take( data, ref position, 8 );

		if ( count == 1 )
		{
			symbols[0] = (byte)Bits.Take( data, ref position, 8 );
			return 1;
		}

		int width = Bits.Take( data, ref position, 3 );
		if ( width > 4 )
			return 0;

		for ( int i = 0; i < count; i++ )
		{
			symbols[i] = (byte)Bits.Take( data, ref position, 8 );
			int length = Bits.Take( data, ref position, width ) + 1;
			if ( length > MaxCodeLength )
				return 0;

			codeLengths[i] = (byte)length;
		}

		return count;
	}

	int ReadSymbolRanges( ReadOnlySpan<byte> data, ref int position )
	{
		int fieldWidth = Bits.Take( data, ref position, 2 );
		int count = Bits.Take( data, ref position, 8 ) + 1;
		int rangeInfo = ReadRangeInfo( data, ref position, count );

		// One number for each symbol's code length, then those that describe the ranges.
		Span<byte> unary = stackalloc byte[512];
		unary = unary.Slice( 0, count + rangeInfo );

		for ( int i = 0; i < unary.Length; i++ )
		{
			int zeros = BitOperations.LeadingZeroCount( Bits.PeekForward( data, position ) );

			// No valid table has a number anywhere near this.
			if ( zeros >= 32 )
				return 0;

			unary[i] = (byte)zeros;
			position += zeros + 1;
		}

		// Each length is given as the difference from a running average, in quarters.
		int sum = 30;

		for ( int i = 0; i < count; i++ )
		{
			int value = (unary[i] << fieldWidth) + Bits.Take( data, ref position, fieldWidth );
			int difference = (value >> 1) ^ -(value & 1);
			int length = difference + (sum >> 2) + 1;
			if ( length < 1 || length > MaxCodeLength )
				return 0;

			codeLengths[i] = (byte)length;
			sum += difference;
		}

		return ReadRanges( data, ref position, count, unary.Slice( count ) ) ? count : 0;
	}

	/// <summary>
	/// Reads how many numbers describe the symbol ranges, in truncated binary.
	/// </summary>
	static int ReadRangeInfo( ReadOnlySpan<byte> data, ref int position, int symbolCount )
	{
		if ( symbolCount == 256 )
			return 0;

		int choices = 2 * Math.Min( 257 - symbolCount, symbolCount );
		int width = BitOperations.Log2( (uint)choices - 1 ) + 1;
		int shortCodes = (1 << width) - choices;

		int value = Bits.Take( data, ref position, width - 1 );
		if ( value < shortCodes )
			return value;

		return 2 * value + Bits.Take( data, ref position, 1 ) - shortCodes;
	}

	/// <summary>
	/// Lists the symbols: ranges of consecutive values with gaps between them.
	/// </summary>
	bool ReadRanges( ReadOnlySpan<byte> data, ref int position, int count, ReadOnlySpan<byte> widths )
	{
		int symbol = 0;
		int filled = 0;
		int next = 0;

		if ( (widths.Length & 1) != 0 && !TakeGap( data, ref position, widths[next++], ref symbol ) )
			return false;

		while ( next < widths.Length )
		{
			int width = widths[next++];
			if ( width > 8 )
				return false;

			int size = Bits.Take( data, ref position, width ) + (1 << width);

			// The last range needs at least one symbol.
			if ( size >= count - filled || !AddRange( symbol, size, ref filled ) )
				return false;

			symbol += size;

			if ( !TakeGap( data, ref position, widths[next++], ref symbol ) )
				return false;
		}

		return AddRange( symbol, count - filled, ref filled );
	}

	static bool TakeGap( ReadOnlySpan<byte> data, ref int position, int width, ref int symbol )
	{
		if ( width > 7 )
			return false;

		symbol += Bits.Take( data, ref position, width + 1 ) + (2 << width) - 1;
		return true;
	}

	bool AddRange( int symbol, int size, ref int filled )
	{
		if ( symbol + size > 256 )
			return false;

		for ( int i = 0; i < size; i++ )
			symbols[filled++] = (byte)(symbol + i);

		return true;
	}

	/// <summary>
	/// Gives out the codes, shortest first, and writes each to all places whose low bits match it.
	/// </summary>
	bool BuildLookup( int count )
	{
		// How much of the code space is taken. It's also the next code, with zeros added up to 11 bits.
		int taken = 0;

		for ( int length = 1; length <= MaxCodeLength; length++ )
		{
			for ( int i = 0; i < count; i++ )
			{
				if ( codeLengths[i] != length )
					continue;

				if ( taken >= LookupSize )
					return false;

				ushort entry = (ushort)((symbols[i] << 8) | length);
				for ( int place = mirrored[taken]; place < LookupSize; place += 1 << length )
					lookup[place] = entry;

				taken += LookupSize >> length;
			}
		}

		return taken == LookupSize;
	}

	/// <summary>
	/// Reads three streams that take turns: A forwards from the front, C backwards from the end, and
	/// B forwards from where A ends.
	/// </summary>
	bool DecodePart( ReadOnlySpan<byte> part, Span<byte> target )
	{
		if ( part.Length < 2 )
			return false;

		int sizeA = part[0] | (part[1] << 8);
		part = part.Slice( 2 );
		if ( sizeA > part.Length )
			return false;

		ReadOnlySpan<byte> partB = part.Slice( sizeA );
		ReadOnlySpan<ushort> table = lookup.AsSpan( 0, LookupSize );

		// Positions in bits, counted from where each stream starts.
		int positionA = 0;
		int positionB = 0;
		int positionC = 0;
		int at = 0;

		// A refill gives at least 57 bits, enough for 5 codes. The sum of the entries has the number of
		// used bits, at most 55, in its low byte.
		while ( at <= target.Length - 15 )
		{
			int byteA = positionA >> 3;
			int byteB = positionB >> 3;
			int byteC = partB.Length - 8 - (positionC >> 3);
			if ( byteA > part.Length - 8 || byteB > partB.Length - 8 || byteC < 0 )
				break;

			ulong a = Bits.Read64( part, byteA ) >> (positionA & 7);
			ulong b = Bits.Read64( partB, byteB ) >> (positionB & 7);
			ulong c = Bits.SwapBytes( Bits.Read64( partB, byteC ) ) >> (positionC & 7);
			Span<byte> group = target.Slice( at, 15 );

			int a0 = table[(int)a & (LookupSize - 1)];
			int b0 = table[(int)b & (LookupSize - 1)];
			int c0 = table[(int)c & (LookupSize - 1)];
			a >>= a0;
			b >>= b0;
			c >>= c0;
			group[0] = (byte)(a0 >> 8);
			group[1] = (byte)(c0 >> 8);
			group[2] = (byte)(b0 >> 8);

			int a1 = table[(int)a & (LookupSize - 1)];
			int b1 = table[(int)b & (LookupSize - 1)];
			int c1 = table[(int)c & (LookupSize - 1)];
			a >>= a1;
			b >>= b1;
			c >>= c1;
			group[3] = (byte)(a1 >> 8);
			group[4] = (byte)(c1 >> 8);
			group[5] = (byte)(b1 >> 8);

			int a2 = table[(int)a & (LookupSize - 1)];
			int b2 = table[(int)b & (LookupSize - 1)];
			int c2 = table[(int)c & (LookupSize - 1)];
			a >>= a2;
			b >>= b2;
			c >>= c2;
			group[6] = (byte)(a2 >> 8);
			group[7] = (byte)(c2 >> 8);
			group[8] = (byte)(b2 >> 8);

			int a3 = table[(int)a & (LookupSize - 1)];
			int b3 = table[(int)b & (LookupSize - 1)];
			int c3 = table[(int)c & (LookupSize - 1)];
			a >>= a3;
			b >>= b3;
			c >>= c3;
			group[9] = (byte)(a3 >> 8);
			group[10] = (byte)(c3 >> 8);
			group[11] = (byte)(b3 >> 8);

			int a4 = table[(int)a & (LookupSize - 1)];
			int b4 = table[(int)b & (LookupSize - 1)];
			int c4 = table[(int)c & (LookupSize - 1)];
			group[12] = (byte)(a4 >> 8);
			group[13] = (byte)(c4 >> 8);
			group[14] = (byte)(b4 >> 8);

			positionA += (a0 + a1 + a2 + a3 + a4) & 0xFF;
			positionB += (b0 + b1 + b2 + b3 + b4) & 0xFF;
			positionC += (c0 + c1 + c2 + c3 + c4) & 0xFF;
			at += 15;
		}

		// The groups above are whole turns, so this starts with stream A again.
		for ( int turn = 0; at < target.Length; at++ )
		{
			int window = turn switch
			{
				0 => Bits.PeekLowFirst( part, positionA ),
				1 => Bits.PeekLowFirstBackward( partB, positionC ),
				_ => Bits.PeekLowFirst( partB, positionB )
			};

			int entry = table[window & (LookupSize - 1)];
			target[at] = (byte)(entry >> 8);

			if ( turn == 0 )
				positionA += entry & 0xFF;
			else if ( turn == 1 )
				positionC += entry & 0xFF;
			else
				positionB += entry & 0xFF;

			turn = turn == 2 ? 0 : turn + 1;
		}

		return Bits.ToBytes( positionA ) == sizeA
			&& Bits.ToBytes( positionB ) + Bits.ToBytes( positionC ) == partB.Length;
	}
}

/// <summary>
/// Reading numbers and bits out of bytes. Beyond either end of the data there are only zeros.
/// </summary>
static class Bits
{
	const ulong LowBits = 0x7F7F7F7F7F7F7F7F;

	public static ulong Read64( ReadOnlySpan<byte> data, int at ) => BitConverter.ToUInt64( data.Slice( at, 8 ) );

	public static void Write64( Span<byte> data, int at, ulong value ) => BitConverter.TryWriteBytes( data.Slice( at, 8 ), value );

	public static int BigEndian24( ReadOnlySpan<byte> data ) => (data[0] << 16) | (data[1] << 8) | data[2];

	/// <summary>How many bytes the given number of bits begins.</summary>
	public static int ToBytes( int bits ) => (bits + 7) >> 3;

	/// <summary>Adds 8 pairs of bytes, each on its own.</summary>
	public static ulong AddBytes( ulong a, ulong b ) => ((a & LowBits) + (b & LowBits)) ^ ((a ^ b) & ~LowBits);

	public static ulong SwapBytes( ulong value )
	{
		value = ((value >> 8) & 0x00FF00FF00FF00FF) | ((value & 0x00FF00FF00FF00FF) << 8);
		value = ((value >> 16) & 0x0000FFFF0000FFFF) | ((value & 0x0000FFFF0000FFFF) << 16);
		return BitOperations.RotateLeft( value, 32 );
	}

	/// <summary>
	/// The next bits of an MSB-first stream, starting at the top of the result. At least 57 are valid.
	/// </summary>
	public static ulong PeekForward( ReadOnlySpan<byte> data, int position )
	{
		int at = position >> 3;
		ulong word = at <= data.Length - 8 ? SwapBytes( Read64( data, at ) ) : GatherForward( data, at );
		return word << (position & 7);
	}

	/// <summary>
	/// The same for a stream that runs backwards from the end of the data.
	/// </summary>
	public static ulong PeekBackward( ReadOnlySpan<byte> data, int position )
	{
		int at = data.Length - 8 - (position >> 3);
		ulong word = at >= 0 ? Read64( data, at ) : GatherBackward( data, at );
		return word << (position & 7);
	}

	/// <summary>Reads up to 32 bits of an MSB-first stream.</summary>
	public static int Take( ReadOnlySpan<byte> data, ref int position, int count )
	{
		ulong word = PeekForward( data, position );
		position += count;
		return (int)((word >> 1) >> (63 - count));
	}

	/// <summary>At least 11 bits of an LSB-first stream.</summary>
	public static int PeekLowFirst( ReadOnlySpan<byte> data, int position )
	{
		int at = position >> 3;
		return (ByteAt( data, at ) | (ByteAt( data, at + 1 ) << 8) | (ByteAt( data, at + 2 ) << 16)) >> (position & 7);
	}

	/// <summary>The same for a stream that runs backwards from the end of the data.</summary>
	public static int PeekLowFirstBackward( ReadOnlySpan<byte> data, int position )
	{
		int at = data.Length - 1 - (position >> 3);
		return (ByteAt( data, at ) | (ByteAt( data, at - 1 ) << 8) | (ByteAt( data, at - 2 ) << 16)) >> (position & 7);
	}

	static int ByteAt( ReadOnlySpan<byte> data, int at ) => (uint)at < (uint)data.Length ? data[at] : 0;

	static ulong GatherForward( ReadOnlySpan<byte> data, int at )
	{
		ulong word = 0;
		for ( int i = 0; i < 8; i++ )
			word = (word << 8) | (uint)ByteAt( data, at + i );

		return word;
	}

	static ulong GatherBackward( ReadOnlySpan<byte> data, int at )
	{
		ulong word = 0;
		for ( int i = 7; i >= 0; i-- )
			word = (word << 8) | (uint)ByteAt( data, at + i );

		return word;
	}
}
