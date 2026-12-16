using System.Buffers.Binary;
using Sandbox.Utility;

namespace Unity;

/// <summary>A sound clip, in a sound bank with one sample that holds either plain PCM or Vorbis packets.</summary>
internal sealed class AudioData
{
	const int Pcm16 = 2, Vorbis = 15;

	public string Name { get; }
	public int Channels { get; private set; }
	public int Rate { get; private set; }
	public int Samples { get; private set; }

	/// <summary>The first and last sample of the part that repeats, if the clip has one.</summary>
	public (int Start, int End)? Loop { get; private set; }

	/// <summary>Interleaved 16-bit samples, or null for Vorbis clips.</summary>
	public byte[] Pcm { get; private set; }

	/// <summary>A complete Ogg Vorbis file, or null for PCM clips.</summary>
	public byte[] Ogg { get; private set; }

	public AudioData( UnityData game, ObjectRef asset, VorbisHeaders headers )
	{
		var reader = asset.Open();
		Name = reader.String();
		reader.Skip( 20 ); // load type, channels, rate, bits, length
		reader.Skip( 4 + 4 + 4 ); // flags, subsound, flags
		var source = reader.String();
		long offset = reader.Int64(), size = reader.Int64();
		Parse( game.Read( source, offset, checked((int)size) ), headers );
	}

	static ReadOnlySpan<int> Rates => [4000, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000, 96000];

	void Parse( ReadOnlySpan<byte> bank, VorbisHeaders headers )
	{
		static int Int32( ReadOnlySpan<byte> data ) => BinaryPrimitives.ReadInt32LittleEndian( data );

		if ( !bank.StartsWith( "FSB5"u8 ) || Int32( bank[4..] ) != 1 )
			throw new InvalidDataException( $"Sound {Name} isn't a supported sound bank." );
		int sampleHeaderSize = Int32( bank[12..] ), nameSize = Int32( bank[16..] ), dataSize = Int32( bank[20..] );
		int format = Int32( bank[24..] );
		var sample = bank.Slice( 60, sampleHeaderSize );
		var data = bank.Slice( 60 + sampleHeaderSize + nameSize, dataSize );

		ulong header = BinaryPrimitives.ReadUInt64LittleEndian( sample );
		int rate = (int)(header >> 1 & 15);
		if ( rate >= Rates.Length ) throw new InvalidDataException( $"Sound {Name} has an invalid sample rate." );
		Rate = Rates[rate];
		Channels = (int)(header >> 5 & 3) switch { 0 => 1, 1 => 2, 2 => 6, _ => 8 };
		data = data[((int)(header >> 7 & 0x7FFFFFF) * 32)..];
		Samples = (int)(header >> 34);

		uint setup = 0;
		sample = sample[8..];
		for ( bool more = (header & 1) != 0; more; )
		{
			uint chunk = (uint)Int32( sample );
			more = (chunk & 1) != 0;
			int length = (int)(chunk >> 1 & 0xFFFFFF);
			var body = sample.Slice( 4, length );
			switch ( chunk >> 25 )
			{
				case 1: Channels = body[0]; break;
				case 2: Rate = Int32( body ); break;
				case 3: Loop = (Int32( body ), Int32( body[4..] )); break;
				case 11: setup = (uint)Int32( body ); break;
			}
			sample = sample[(4 + length)..];
		}

		if ( format == Pcm16 )
			Pcm = data[..Math.Min( Samples * Channels * 2, data.Length )].ToArray();
		else if ( format == Vorbis )
			Ogg = WriteOgg( data, headers[setup] );
		else
			throw new NotSupportedException( $"Sound {Name} uses unsupported sound bank format {format}." );
	}

	/// <summary>Sound banks drop the Ogg container and headers, and leave a length before each packet.</summary>
	byte[] WriteOgg( ReadOnlySpan<byte> data, byte[] setup )
	{
		var ogg = new OggWriter();
		var info = VorbisInfo.Read( setup );

		var identification = new byte[30];
		identification[0] = 1;
		"vorbis"u8.CopyTo( identification.AsSpan( 1 ) );
		identification[11] = (byte)Channels;
		BinaryPrimitives.WriteInt32LittleEndian( identification.AsSpan( 12 ), Rate );
		identification[28] = VorbisInfo.ShortBlockBits | VorbisInfo.LongBlockBits << 4;
		identification[29] = 1;
		ogg.Write( identification, 0, true );
		ogg.Write( [3, .. "vorbis"u8, 0, 0, 0, 0, 0, 0, 0, 0, 1], 0, false );
		ogg.Write( setup, 0, true );

		// Each packet finishes the half of the previous window that it overlaps.
		long position = 0;
		int previous = 0;
		while ( data.Length >= 2 )
		{
			int length = BinaryPrimitives.ReadUInt16LittleEndian( data );
			if ( length == 0 || length + 2 > data.Length ) break;
			var packet = data.Slice( 2, length );
			data = data[(length + 2)..];

			int window = info.IsLong( packet[0] ) ? 1 << VorbisInfo.LongBlockBits : 1 << VorbisInfo.ShortBlockBits;
			if ( previous != 0 ) position += (previous + window) / 4;
			previous = window;
			ogg.Write( packet, Math.Min( position, Samples ), false );
		}
		return ogg.Finish();
	}

	/// <summary>The part of a setup header that tells the length of a packet's window.</summary>
	readonly record struct VorbisInfo( int ModeBits, uint LongModes )
	{
		public const int ShortBlockBits = 8, LongBlockBits = 11;

		public bool IsLong( byte packet ) => (LongModes >> (packet >> 1 & (1 << ModeBits) - 1) & 1) != 0;

		/// <summary>
		/// Modes are the last thing in the header, 41 bits each, with a count before them and a framing bit after. Two of
		/// each mode's fields are always zero, so reading back from the end finds where they start.
		/// </summary>
		public static VorbisInfo Read( byte[] setup )
		{
			int Bits( int position, int count )
			{
				int value = 0;
				for ( int i = 0; i < count; i++ ) value |= (setup[(position + i) >> 3] >> ((position + i) & 7) & 1) << i;
				return value;
			}

			int end = setup.Length * 8 - 1;
			while ( Bits( end, 1 ) == 0 ) end--;

			// The end of a mode can look like a count too, so the longest run with a matching count is the right one.
			uint flags = 0, foundFlags = 0;
			int found = 0;
			for ( int count = 1; count <= 32 && end - count * 41 - 6 > 0; count++ )
			{
				int mode = end - count * 41;
				if ( Bits( mode + 1, 16 ) != 0 || Bits( mode + 17, 16 ) != 0 ) break;
				flags = flags << 1 | (uint)Bits( mode, 1 );
				if ( Bits( mode - 6, 6 ) == count - 1 ) (found, foundFlags) = (count, flags);
			}
			if ( found == 0 ) throw new InvalidDataException( "Vorbis setup header has no modes." );
			return new( System.Numerics.BitOperations.Log2( (uint)found * 2 - 1 ), foundFlags );
		}
	}

	sealed class OggWriter
	{
		static readonly uint[] crcTable = [.. Enumerable.Range( 0, 256 ).Select( i =>
		{
			uint crc = (uint)i << 24;
			for ( int bit = 0; bit < 8; bit++ ) crc = (crc & 0x80000000) != 0 ? crc << 1 ^ 0x04C11DB7 : crc << 1;
			return crc;
		} )];

		readonly MemoryStream output = new();
		readonly List<byte> lacing = [];
		readonly MemoryStream body = new();
		long position;
		int pages;

		/// <summary>Adds a packet that ends at the given sample. The first headers each have to end their page.</summary>
		public void Write( ReadOnlySpan<byte> packet, long sample, bool endPage )
		{
			int segments = packet.Length / 255 + 1;
			if ( lacing.Count + segments > 255 ) Flush( 0 );
			for ( int i = 1; i < segments; i++ ) lacing.Add( 255 );
			lacing.Add( (byte)(packet.Length % 255) );
			body.Write( packet );
			position = sample;
			if ( endPage ) Flush( 0 );
		}

		public byte[] Finish()
		{
			const int last = 4;
			Flush( last );
			return output.ToArray();
		}

		void Flush( byte flags )
		{
			const int first = 2;
			if ( lacing.Count == 0 && flags == 0 ) return;
			var page = new byte[27 + lacing.Count + body.Length];
			"OggS"u8.CopyTo( page );
			page[5] = pages == 0 ? (byte)(flags | first) : flags;
			BinaryPrimitives.WriteInt64LittleEndian( page.AsSpan( 6 ), position );
			BinaryPrimitives.WriteInt32LittleEndian( page.AsSpan( 14 ), 1 );
			BinaryPrimitives.WriteInt32LittleEndian( page.AsSpan( 18 ), pages++ );
			page[26] = (byte)lacing.Count;
			lacing.CopyTo( page, 27 );
			body.GetBuffer().AsSpan( 0, (int)body.Length ).CopyTo( page.AsSpan( 27 + lacing.Count ) );

			uint crc = 0;
			foreach ( byte value in page ) crc = crc << 8 ^ crcTable[crc >> 24 ^ value];
			BinaryPrimitives.WriteUInt32LittleEndian( page.AsSpan( 22 ), crc );
			output.Write( page );
			lacing.Clear();
			body.SetLength( 0 );
		}
	}
}

/// <summary>
/// Vorbis clips only store the checksum of their setup header. The headers themselves are in a table in the game's player
/// library, which has one for each quality, rate and channel count.
/// </summary>
internal sealed class VorbisHeaders( Func<byte[]> readPlayer )
{
	const int EntrySize = 32;

	readonly Lazy<Dictionary<uint, byte[]>> headers = new( () => ReadTable( readPlayer() ) );

	public byte[] this[uint checksum] => headers.Value.TryGetValue( checksum, out var header )
		? header
		: throw new InvalidDataException( $"The game's player has no Vorbis header {checksum:x8}." );

	static Dictionary<uint, byte[]> ReadTable( ReadOnlySpan<byte> player )
	{
		int pe = BinaryPrimitives.ReadInt32LittleEndian( player[0x3C..] );
		int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian( player[(pe + 6)..] );
		int optionalSize = BinaryPrimitives.ReadUInt16LittleEndian( player[(pe + 20)..] );
		ulong imageBase = BinaryPrimitives.ReadUInt64LittleEndian( player[(pe + 48)..] );
		var sections = new (uint Address, uint Size, uint Offset)[sectionCount];
		for ( int i = 0; i < sectionCount; i++ )
		{
			var section = player[(pe + 24 + optionalSize + i * 40)..];
			sections[i] = (BinaryPrimitives.ReadUInt32LittleEndian( section[12..] ), BinaryPrimitives.ReadUInt32LittleEndian( section[16..] ),
				BinaryPrimitives.ReadUInt32LittleEndian( section[20..] ));
		}

		int Offset( ulong pointer )
		{
			ulong address = pointer - imageBase;
			foreach ( var section in sections )
				if ( address >= section.Address && address - section.Address < section.Size )
					return (int)(address - section.Address + section.Offset);
			return -1;
		}

		// Entries are a pointer, size and checksum, then for headers that only differ from another in the middle, a pointer to
		// the other, and the offset and length of the part to replace.
		byte[] Header( ReadOnlySpan<byte> player, int entry )
		{
			if ( entry < 0 || entry + EntrySize > player.Length ) return null;
			var data = player[entry..];
			int start = Offset( BinaryPrimitives.ReadUInt64LittleEndian( data ) );
			int size = BinaryPrimitives.ReadInt32LittleEndian( data[8..] );
			uint checksum = BinaryPrimitives.ReadUInt32LittleEndian( data[12..] );
			int other = Offset( BinaryPrimitives.ReadUInt64LittleEndian( data[16..] ) );
			int patch = BinaryPrimitives.ReadInt32LittleEndian( data[24..] ), patchSize = BinaryPrimitives.ReadInt32LittleEndian( data[28..] );
			if ( start < 0 || size is < 16 or > 0x10000 || patch < 0 || patchSize < 0 || patch + patchSize > size ) return null;

			int source = other < 0 ? start : other;
			if ( source + size > player.Length || start + patchSize > player.Length ) return null;
			var header = player.Slice( source, size ).ToArray();
			if ( other >= 0 ) player.Slice( start, patchSize ).CopyTo( header.AsSpan( patch ) );
			return header.AsSpan().StartsWith( "\x05vorbis"u8 ) && Crc32.FromBytes( header ) == checksum ? header : null;
		}

		var table = new Dictionary<uint, byte[]>();
		foreach ( var section in sections )
		{
			int end = (int)Math.Min( section.Offset + section.Size, player.Length );
			for ( int entry = (int)section.Offset; entry + EntrySize <= end; entry += 8 )
			{
				while ( Header( player, entry ) is { } header )
				{
					table[BinaryPrimitives.ReadUInt32LittleEndian( player[(entry + 12)..] )] = header;
					entry += EntrySize;
				}
				if ( table.Count > 0 ) return table;
			}
		}
		throw new InvalidDataException( "The game's player has no Vorbis headers." );
	}
}
