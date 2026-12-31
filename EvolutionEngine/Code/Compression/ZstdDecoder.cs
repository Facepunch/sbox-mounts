using System;
using System.Numerics;

namespace EvolutionEngine.Compression;

/// <summary>Decodes Zstandard frames without magic numbers (RFC 8878) which share a dictionary.</summary>
internal sealed partial class ZstdDecoder
{
	const int MaxBlockSize = 1 << 17;

	readonly Tables _dictionaryTables = new();
	readonly byte[] _dictionary;

	public ZstdDecoder( ReadOnlySpan<byte> dictionary )
	{
		if ( dictionary.Length >= 8 && BitConverter.ToUInt32( dictionary ) == 0xEC30A437 )
		{
			var src = dictionary[8..];
			_dictionaryTables.Literals = ReadHuffmanTable( ref src );
			_dictionaryTables.Offsets = ReadFseTable( ref src, 8, 31 );
			_dictionaryTables.MatchLengths = ReadFseTable( ref src, 9, 52 );
			_dictionaryTables.LiteralLengths = ReadFseTable( ref src, 9, 35 );
			for ( int i = 0; i < 3; i++ ) _dictionaryTables.Recent[i] = BitConverter.ToInt32( src[(i * 4)..] );
			dictionary = src[12..];
		}
		_dictionary = dictionary.ToArray();
	}

	/// <summary>Fills <paramref name="dst"/>, whose length must be the decompressed size.</summary>
	public void Decode( ReadOnlySpan<byte> src, Span<byte> dst )
	{
		int descriptor = src[0];
		bool singleSegment = (descriptor & 0x20) != 0;
		int header = 1 + (singleSegment ? 0 : 1);
		header += (descriptor & 3) switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
		header += (descriptor >> 6) switch { 0 => singleSegment ? 1 : 0, 1 => 2, 2 => 4, _ => 8 };
		src = src[header..];

		var tables = new Tables( _dictionaryTables );
		int written = 0;
		for ( bool last = false; !last; )
		{
			int block = src[0] | src[1] << 8 | src[2] << 16;
			int size = block >> 3;
			src = src[3..];
			last = (block & 1) != 0;
			switch ( block >> 1 & 3 )
			{
				case 0:
					src[..size].CopyTo( dst[written..] );
					written += size;
					break;
				case 1:
					dst.Slice( written, size ).Fill( src[0] );
					written += size;
					size = 1;
					break;
				case 2:
					DecodeBlock( src[..size], dst, ref written, tables );
					break;
				default:
					throw new InvalidDataException( "Unknown Zstandard block type" );
			}
			src = src[size..];
		}
		if ( written != dst.Length ) throw new InvalidDataException( $"Zstandard frame expands to {written} bytes, expected {dst.Length}" );
	}

	void DecodeBlock( ReadOnlySpan<byte> src, Span<byte> dst, ref int written, Tables tables )
	{
		var literals = ReadLiterals( ref src, tables );
		int count = src[0];
		src = src[1..];
		if ( count == 255 )
		{
			count = src[0] + (src[1] << 8) + 0x7F00;
			src = src[2..];
		}
		else if ( count > 127 )
		{
			count = (count - 128 << 8) + src[0];
			src = src[1..];
		}

		if ( count > 0 )
		{
			int modes = src[0];
			src = src[1..];
			tables.LiteralLengths = ReadSequenceTable( ref src, modes >> 6, tables.LiteralLengths, DefaultLiteralLengths, 9, 35 );
			tables.Offsets = ReadSequenceTable( ref src, modes >> 4 & 3, tables.Offsets, DefaultOffsets, 8, 31 );
			tables.MatchLengths = ReadSequenceTable( ref src, modes >> 2 & 3, tables.MatchLengths, DefaultMatchLengths, 9, 52 );

			var reader = new BackwardReader( src );
			int literalState = reader.Read( tables.LiteralLengths.Bits );
			int offsetState = reader.Read( tables.Offsets.Bits );
			int matchState = reader.Read( tables.MatchLengths.Bits );
			for ( int i = 0; i < count; i++ )
			{
				var literalEntry = tables.LiteralLengths.Entries[literalState];
				var offsetEntry = tables.Offsets.Entries[offsetState];
				var matchEntry = tables.MatchLengths.Entries[matchState];
				int offsetValue = (1 << offsetEntry.Symbol) + reader.Read( offsetEntry.Symbol );
				int matchLength = MatchLengthBase[matchEntry.Symbol] + reader.Read( MatchLengthBits[matchEntry.Symbol] );
				int literalLength = LiteralLengthBase[literalEntry.Symbol] + reader.Read( LiteralLengthBits[literalEntry.Symbol] );
				if ( i + 1 < count )
				{
					literalState = literalEntry.Next + reader.Read( literalEntry.Bits );
					matchState = matchEntry.Next + reader.Read( matchEntry.Bits );
					offsetState = offsetEntry.Next + reader.Read( offsetEntry.Bits );
				}

				literals[..literalLength].CopyTo( dst[written..] );
				literals = literals[literalLength..];
				written += literalLength;
				int from = written - ResolveOffset( tables.Recent, offsetValue, literalLength == 0 );
				for ( int end = written + matchLength; written < end; written++, from++ )
					dst[written] = from >= 0 ? dst[from] : _dictionary[_dictionary.Length + from];
			}
			if ( reader.Position != 0 ) throw new InvalidDataException( "Zstandard sequences not fully used" );
		}
		literals.CopyTo( dst[written..] );
		written += literals.Length;
	}

	static int ResolveOffset( int[] recent, int value, bool noLiterals )
	{
		int slot = value > 3 ? 3 : value - 1 + (noLiterals ? 1 : 0);
		int offset = value > 3 ? value - 3 : slot == 3 ? recent[0] - 1 : recent[slot];
		if ( slot >= 2 ) recent[2] = recent[1];
		if ( slot >= 1 ) recent[1] = recent[0];
		recent[0] = offset;
		return offset > 0 ? offset : throw new InvalidDataException( "Bad Zstandard offset" );
	}

	static ReadOnlySpan<byte> ReadLiterals( ref ReadOnlySpan<byte> src, Tables tables )
	{
		int type = src[0] & 3, format = src[0] >> 2 & 3;
		int size;
		if ( type < 2 )
		{
			int header = format switch { 1 => 2, 3 => 3, _ => 1 };
			size = header == 1 ? src[0] >> 3 : (src[0] | src[1] << 8 | (header == 3 ? src[2] << 16 : 0)) >> 4;
			src = src[header..];
			ReadOnlySpan<byte> plain;
			if ( type == 0 )
			{
				plain = src[..size];
				src = src[size..];
				return plain;
			}
			if ( size > MaxBlockSize ) throw new InvalidDataException( "Zstandard block too large" );
			var repeated = new byte[size];
			Array.Fill( repeated, src[0] );
			src = src[1..];
			return repeated;
		}

		int headerSize = Math.Max( 3, format + 2 ), sizeBits = format switch { 2 => 14, 3 => 18, _ => 10 };
		long bits = 0;
		for ( int i = 0; i < headerSize; i++ ) bits |= (long)src[i] << i * 8;
		size = (int)(bits >> 4) & (1 << sizeBits) - 1;
		int packed = (int)(bits >> 4 + sizeBits) & (1 << sizeBits) - 1;
		if ( size > MaxBlockSize ) throw new InvalidDataException( "Zstandard block too large" );
		var body = src.Slice( headerSize, packed );
		src = src[(headerSize + packed)..];
		if ( type == 2 ) tables.Literals = ReadHuffmanTable( ref body );
		if ( tables.Literals is null ) throw new InvalidDataException( "Missing Zstandard literal table" );

		var literals = new byte[size];
		if ( format == 0 )
		{
			DecodeLiteralStream( body, literals, tables.Literals );
			return literals;
		}
		int part = (size + 3) / 4, start = 6;
		for ( int i = 0; i < 4; i++ )
		{
			int length = i == 3 ? body.Length - start : body[i * 2] | body[i * 2 + 1] << 8;
			DecodeLiteralStream( body.Slice( start, length ), i == 3 ? literals.AsSpan( part * 3 ) : literals.AsSpan( part * i, part ), tables.Literals );
			start += length;
		}
		return literals;
	}

	static void DecodeLiteralStream( ReadOnlySpan<byte> src, Span<byte> dst, Table table )
	{
		var reader = new BackwardReader( src );
		for ( int i = 0; i < dst.Length; i++ )
		{
			var entry = table.Entries[reader.Peek( table.Bits )];
			reader.Position -= entry.Bits;
			dst[i] = entry.Symbol;
		}
		if ( reader.Position != 0 ) throw new InvalidDataException( "Zstandard literals not fully used" );
	}

	/// <summary>Reads bits towards the start of the data, from below the highest set bit of the last byte.</summary>
	ref struct BackwardReader( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> _data = data;

		public int Position = data.Length * 8 - 8 + BitOperations.Log2( data[^1] );

		/// <summary>The next bits. Those before the start of the data are zero.</summary>
		public readonly int Peek( int count )
		{
			int start = Position - count;
			ulong bits = 0;
			for ( int i = start >> 3; i <= Position - 1 >> 3; i++ )
				if ( i >= 0 ) bits |= (ulong)_data[i] << i * 8 - (start & ~7);
			return (int)(bits >> (start & 7) & (1ul << count) - 1);
		}

		public int Read( int count )
		{
			int value = Peek( count );
			Position -= count;
			return value;
		}
	}
}
