using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Unity;

/// <summary>Puts FMOD's Vorbis packets, each after its 16-bit length, back into an Ogg stream with the three headers before them.</summary>
internal static class OggVorbis
{
	const int MaxPageData = 4096;
	const uint Serial = 0x53434c21;

	public static byte[] Write( ReadOnlySpan<byte> data, int channels, int rate, long samples, VorbisSetups.Setup setup )
	{
		var page = new Page();
		page.Add( Identification( channels, rate, setup ), 0 );
		page.Flush( Page.First );
		page.Add( Comment(), 0 );
		page.Add( setup.Packet, 0 );
		page.Flush( 0 );

		// A packet ends samples from the middle of the previous one's window to the middle of its own.
		int modeBits = 32 - BitOperations.LeadingZeroCount( (uint)Math.Max( setup.LargeModes.Length - 1, 0 ) );
		int previous = 0;
		long position = 0;
		while ( data.Length >= 2 )
		{
			int length = BinaryPrimitives.ReadUInt16LittleEndian( data );
			if ( length == 0 || length > data.Length - 2 ) break;
			var packet = data.Slice( 2, length );
			data = data[(2 + length)..];

			int mode = packet[0] >> 1 & (1 << modeBits) - 1;
			int block = mode < setup.LargeModes.Length && setup.LargeModes[mode] ? setup.LargeBlock : setup.SmallBlock;
			if ( previous != 0 ) position += previous / 4 + block / 4;
			previous = block;

			// Banks can hold the encoder's last packets past the clip's length. Decoders cut only the last page short, and only
			// from the end if it isn't also the first page of sound, so the packet that reaches the end gets a page of its own.
			bool last = position >= samples;
			if ( last || !page.Fits( length ) ) page.Flush( 0 );
			page.Add( packet, position );
			if ( last ) break;
		}
		page.EndAt( samples );
		page.Flush( Page.Last );
		return page.Output.ToArray();
	}

	static byte[] Identification( int channels, int rate, VorbisSetups.Setup setup )
	{
		var packet = new byte[30];
		packet[0] = 1;
		"vorbis"u8.CopyTo( packet.AsSpan( 1 ) );
		packet[11] = (byte)channels;
		BinaryPrimitives.WriteInt32LittleEndian( packet.AsSpan( 12 ), rate );
		packet[28] = (byte)(BitOperations.Log2( (uint)setup.SmallBlock ) | BitOperations.Log2( (uint)setup.LargeBlock ) << 4);
		packet[29] = 1; // framing
		return packet;
	}

	static byte[] Comment()
	{
		var vendor = Encoding.ASCII.GetBytes( "s&box Unity mount" );
		var packet = new byte[7 + 4 + vendor.Length + 4 + 1];
		packet[0] = 3;
		"vorbis"u8.CopyTo( packet.AsSpan( 1 ) );
		BinaryPrimitives.WriteInt32LittleEndian( packet.AsSpan( 7 ), vendor.Length );
		vendor.CopyTo( packet, 11 );
		packet[^1] = 1; // framing, after no comments
		return packet;
	}

	/// <summary>Packets waiting to be written as a page, which ends where its last packet does.</summary>
	sealed class Page
	{
		public const byte First = 2, Last = 4;

		public readonly MemoryStream Output = new();
		readonly List<byte> lacing = [];
		readonly MemoryStream body = new();
		long granule = -1;
		int sequence;

		public bool Fits( int length ) => lacing.Count + length / 255 + 1 <= 255 && body.Length + length <= MaxPageData;

		public void Add( ReadOnlySpan<byte> packet, long position )
		{
			for ( int n = packet.Length; ; n -= 255 )
			{
				lacing.Add( (byte)Math.Min( n, 255 ) );
				if ( n < 255 ) break;
			}
			body.Write( packet );
			granule = position;
		}

		public void EndAt( long position )
		{
			if ( lacing.Count > 0 ) granule = position;
		}

		public void Flush( byte flags )
		{
			if ( lacing.Count == 0 ) return;
			var header = new byte[27 + lacing.Count];
			"OggS"u8.CopyTo( header );
			header[5] = flags;
			BinaryPrimitives.WriteInt64LittleEndian( header.AsSpan( 6 ), granule );
			BinaryPrimitives.WriteUInt32LittleEndian( header.AsSpan( 14 ), Serial );
			BinaryPrimitives.WriteInt32LittleEndian( header.AsSpan( 18 ), sequence++ );
			header[26] = (byte)lacing.Count;
			lacing.CopyTo( header, 27 );
			var data = body.ToArray();
			BinaryPrimitives.WriteUInt32LittleEndian( header.AsSpan( 22 ), Crc( Crc( 0, header ), data ) );
			Output.Write( header );
			Output.Write( data );
			lacing.Clear();
			body.SetLength( 0 );
		}
	}

	static readonly uint[] table = MakeTable();

	static uint[] MakeTable()
	{
		var result = new uint[256];
		for ( uint i = 0; i < 256; i++ )
		{
			uint r = i << 24;
			for ( int bit = 0; bit < 8; bit++ ) r = (r & 0x80000000) != 0 ? r << 1 ^ 0x04C11DB7 : r << 1;
			result[i] = r;
		}
		return result;
	}

	/// <summary>Ogg's CRC32: polynomial 0x04C11DB7, not reflected, starting at zero.</summary>
	static uint Crc( uint crc, ReadOnlySpan<byte> data )
	{
		foreach ( byte b in data ) crc = crc << 8 ^ table[(crc >> 24) ^ b];
		return crc;
	}
}
