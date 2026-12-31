using System.Buffers.Binary;

namespace UnrealEngine5.Wwise;

/// <summary>Frame complete Vorbis packets into Ogg pages. The engine handles the actual decode.</summary>
internal sealed class OggStream( int capacity )
{
	readonly MemoryStream stream = new( capacity );
	readonly byte[] page = new byte[27 + 255 + 255 * 255];
	int sequence, segments, size;

	public Span<byte> Data => stream.GetBuffer().AsSpan( 0, (int)stream.Length );

	public Span<byte> Packet( int length, long previousSample = 0 )
	{
		int count = length / 255 + 1;
		if ( count > 255 ) throw new InvalidDataException( "Oversized Vorbis packet." );
		if ( count + segments > 255 || size >= 16384 ) Flush( previousSample );
		var lacing = page.AsSpan( 27 + segments, count );
		lacing.Fill( 255 );
		lacing[^1] = (byte)(length % 255);
		segments += count;
		var packet = page.AsSpan( 27 + 255 + size, length );
		size += length;
		return packet;
	}

	public void Flush( long sample, bool last = false )
	{
		var header = page.AsSpan( 0, 27 + segments );
		"OggS"u8.CopyTo( header );
		header[5] = (byte)(sequence == 0 ? 2 : last ? 4 : 0);
		BinaryPrimitives.WriteInt64LittleEndian( header[6..], sample );
		BinaryPrimitives.WriteInt32LittleEndian( header[14..], 1 );
		BinaryPrimitives.WriteInt32LittleEndian( header[18..], sequence++ );
		header.Slice( 22, 4 ).Clear();
		header[26] = (byte)segments;
		var body = page.AsSpan( 27 + 255, size );
		BinaryPrimitives.WriteUInt32LittleEndian( header[22..], Checksum( body, Checksum( header, 0 ) ) );
		stream.Write( header );
		stream.Write( body );
		size = segments = 0;
	}

	static readonly uint[] Table = CreateTable();

	static uint[] CreateTable()
	{
		var table = new uint[256];
		for ( uint i = 0; i < table.Length; i++ )
		{
			uint v = i << 24;
			for ( int j = 0; j < 8; j++ )
				v = (v << 1) ^ ((v >> 31) * 0x04c11db7u);
			table[i] = v;
		}
		return table;
	}

	static uint Checksum( ReadOnlySpan<byte> bytes, uint crc )
	{
		foreach ( byte b in bytes ) crc = (crc << 8) ^ Table[(crc >> 24) ^ b];
		return crc;
	}
}
