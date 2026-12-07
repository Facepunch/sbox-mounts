using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal readonly record struct UnrealSound( long Offset, int Length, int Channels, uint Rate, int Bits )
{
	public bool IsPcm => Rate != 0;
	public float Duration => IsPcm ? Length / (Channels * (Bits / 8) * (float)Rate) : 0;

	// PCM samples reference their data chunk directly. Other codecs use the complete WAV container.
	public static UnrealSound Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var r = new ExportReader( stream, package, export );
		while ( r.ReadTag( out var tag ) ) stream.Position = tag.End;
		if ( (uint)r.ReadIndex() >= package.Names.Length ) throw new InvalidDataException( "Invalid sound format." );
		if ( package.Version >= 128 ) r.ReadSingle(); // UT2004-derived packages (Killing Floor) store a likelihood/duration float here.
		int end = r.ReadInt32(), size = r.ReadIndex();
		long start = stream.Position;
		if ( size < 0 || start + size != end || end > r.End ) throw new InvalidDataException( "Invalid sound payload." );
		var container = new UnrealSound( start, size, 0, 0, 0 );
		Span<byte> header = stackalloc byte[16];
		if ( size < 12 ) return container;
		stream.ReadExactly( header[..12] );
		if ( !header[..4].SequenceEqual( "RIFF"u8 ) ) return container;
		long riffSize = ReadUInt32LittleEndian( header[4..] ) + 8L;
		// An export may append editor metadata or omit the final RIFF padding byte.
		if ( riffSize >= 12 && riffSize < size ) container = container with { Length = (int)riffSize };
		if ( !header[8..12].SequenceEqual( "WAVE"u8 ) || riffSize < 12 || riffSize > size + 1L ) return container;

		long limit = start + container.Length, offset = 0;
		int channels = 0, bits = 0, length = 0;
		uint rate = 0;
		while ( limit - stream.Position >= 8 )
		{
			stream.ReadExactly( header[..8] );
			int bytes = ReadInt32LittleEndian( header[4..] );
			long data = stream.Position;
			if ( (uint)bytes > limit - data ) return container;
			if ( header[..4].SequenceEqual( "fmt "u8 ) )
			{
				if ( bytes < 16 ) return container;
				stream.ReadExactly( header );
				if ( ReadUInt16LittleEndian( header ) != 1 ) return container;
				channels = ReadUInt16LittleEndian( header[2..] );
				rate = ReadUInt32LittleEndian( header[4..] );
				bits = ReadUInt16LittleEndian( header[14..] );
			}
			else if ( header[..4].SequenceEqual( "data"u8 ) ) (offset, length) = (data, bytes);
			// Leave the stream at the sample payload when data is the final chunk.
			long next = data + bytes + (bytes & 1);
			if ( limit - next < 8 ) break;
			stream.Position = next;
		}
		if ( channels is not (1 or 2) || bits is not (8 or 16) || rate == 0 || length == 0 || length % (channels * (bits / 8)) != 0 ) return container;
		return new( offset, length, channels, rate, bits );
	}
}
