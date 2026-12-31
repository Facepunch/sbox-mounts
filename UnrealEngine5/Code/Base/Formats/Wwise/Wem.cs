using System.Buffers.Binary;

namespace UnrealEngine5.Wwise;

internal readonly ref struct Wem
{
	readonly ReadOnlySpan<byte> format, data;
	public int Samples => Int( format, 24 );
	public int Channels => format[2];
	public int Rate => Int( format, 4 );
	public int LoopStart { get; } = -1;
	public int LoopEnd { get; }

	static int Int( ReadOnlySpan<byte> bytes, int at ) => BinaryPrimitives.ReadInt32LittleEndian( bytes[at..] );

	public Wem( ReadOnlySpan<byte> bytes )
	{
		if ( !bytes.StartsWith( "RIFF"u8 ) || !bytes[8..].StartsWith( "WAVE"u8 ) )
			throw new InvalidDataException( "Expected a Wwise RIFF file." );

		for ( var chunks = bytes[12..]; chunks.Length >= 8; )
		{
			int length = Int( chunks, 4 );
			var payload = chunks.Slice( 8, length );
			if ( chunks.StartsWith( "fmt "u8 ) ) format = payload;
			else if ( chunks.StartsWith( "data"u8 ) ) data = payload;
			else if ( chunks.StartsWith( "smpl"u8 ) && Int( payload, 28 ) > 0 )
			{
				LoopStart = Int( payload, 44 );
				LoopEnd = checked(Int( payload, 48 ) + 1);
			}
			chunks = chunks[(8 + length)..];
		}
		if ( format.Length != 66 || BinaryPrimitives.ReadUInt16LittleEndian( format ) != 0xffff ||
			Channels is < 1 or > 8 || Rate <= 0 || Samples <= 0 || data.IsEmpty ||
			format[64] < 6 || format[65] > 13 || format[64] > format[65] )
			throw new NotSupportedException( "Expected Wwise Vorbis media." );
	}

	public Span<byte> ToOgg()
	{
		var packets = data[Int( format, 40 )..];
		var setup = Next( ref packets );
		if ( data.Length - packets.Length != Int( format, 44 ) || packets.IsEmpty )
			throw new InvalidDataException( "Invalid Wwise packet offset." );

		var ogg = new OggStream( checked(data.Length + data.Length / 16 + 8192) );
		var header = ogg.Packet( 30 );
		"\x01vorbis"u8.CopyTo( header );
		header[11] = (byte)Channels;
		BinaryPrimitives.WriteInt32LittleEndian( header[12..], Rate );
		header[28] = (byte)(format[64] | format[65] << 4);
		header[29] = 1;
		ogg.Flush( 0 );

		var comment = ogg.Packet( 16 );
		comment.Clear();
		"\x03vorbis"u8.CopyTo( comment );
		comment[15] = 1;
		var buffer = new byte[8192];
		int size = new VorbisSetup( setup, buffer ).Write( Channels, out int modeBits, out ulong longModes );
		buffer.AsSpan( 0, size ).CopyTo( ogg.Packet( size ) );
		ogg.Flush( 0 );

		int mask = (1 << modeBits) - 1, previous = 0;
		long sample = 0;
		bool wasLong = false;
		while ( !packets.IsEmpty )
		{
			var packet = Next( ref packets );
			int mode = packet[0] & mask;
			bool isLong = (longModes & (1UL << mode)) != 0;
			bool nextLong = packets.Length >= 3 && (longModes & (1UL << (packets[2] & mask))) != 0;
			var dest = ogg.Packet( packet.Length + 1, sample );

			// Wwise omits the audio packet type and the two neighbouring window flags.
			int shift = isLong ? 3 : 1;
			int flags = isLong ? (wasLong ? 1 : 0) | (nextLong ? 2 : 0) : 0;
			int carry = (mode << 1) | (flags << (modeBits + 1)) | ((packet[0] & ~mask) << shift);
			for ( int i = 1; i < packet.Length; i++ )
			{
				dest[i - 1] = (byte)carry;
				carry = (carry >> 8) | packet[i] << shift;
			}
			dest[^2] = (byte)carry;
			dest[^1] = (byte)(carry >> 8);

			int block = 1 << format[isLong ? 65 : 64];
			if ( previous != 0 ) sample += (previous + block) / 4;
			previous = block;
			wasLong = isLong;
		}
		ogg.Flush( Samples, true );
		return ogg.Data;
	}

	static ReadOnlySpan<byte> Next( ref ReadOnlySpan<byte> packets )
	{
		int length = BinaryPrimitives.ReadUInt16LittleEndian( packets );
		if ( length == 0 ) throw new InvalidDataException( "Empty Vorbis packet." );
		var data = packets.Slice( 2, length );
		packets = packets[(length + 2)..];
		return data;
	}
}
