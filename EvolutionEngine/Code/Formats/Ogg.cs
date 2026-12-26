using System;
using System.Buffers.Binary;

namespace EvolutionEngine.Formats;

/// <summary>Writes Ogg files, which hold the packets of an audio stream.</summary>
internal static class Ogg
{
	const int HeaderSize = 27, LongestSegment = 255;

	static readonly uint[] Checksums = MakeChecksums();

	/// <summary>Gives each packet a page of its own.</summary>
	/// <param name="positions">The sample that each packet ends on.</param>
	public static byte[] Write( IReadOnlyList<ReadOnlyMemory<byte>> packets, IReadOnlyList<long> positions )
	{
		var output = new byte[packets.Sum( x => HeaderSize + x.Length / LongestSegment + 1 + x.Length )];
		var left = output.AsSpan();
		for ( int i = 0; i < packets.Count; i++ )
		{
			var packet = packets[i].Span;
			int segments = packet.Length / LongestSegment + 1;
			if ( segments > 255 ) throw new InvalidDataException( "Audio packet too large" );
			var page = left[..(HeaderSize + segments + packet.Length)];
			left = left[page.Length..];

			"OggS"u8.CopyTo( page );
			page[5] = (byte)((i == 0 ? 2 : 0) | (i == packets.Count - 1 ? 4 : 0));
			BinaryPrimitives.WriteInt64LittleEndian( page[6..], positions[i] );
			BinaryPrimitives.WriteInt32LittleEndian( page[14..], 1 ); // stream
			BinaryPrimitives.WriteInt32LittleEndian( page[18..], i );
			page[26] = (byte)segments;
			page.Slice( HeaderSize, segments - 1 ).Fill( LongestSegment );
			page[HeaderSize + segments - 1] = (byte)(packet.Length % LongestSegment);
			packet.CopyTo( page[(HeaderSize + segments)..] );
			BinaryPrimitives.WriteUInt32LittleEndian( page[22..], Checksum( page ) );
		}
		return output;
	}

	static uint Checksum( ReadOnlySpan<byte> data )
	{
		uint sum = 0;
		foreach ( byte value in data ) sum = sum << 8 ^ Checksums[sum >> 24 ^ value];
		return sum;
	}

	static uint[] MakeChecksums()
	{
		var table = new uint[256];
		for ( uint i = 0; i < table.Length; i++ )
		{
			uint sum = i << 24;
			for ( int bit = 0; bit < 8; bit++ ) sum = (sum & 0x80000000) != 0 ? sum << 1 ^ 0x04C11DB7 : sum << 1;
			table[i] = sum;
		}
		return table;
	}
}
