using System.Buffers.Binary;

namespace DungeonKeeper2;

/// <summary>
/// A sound bank: a table of offsets to sounds, each with a small header. Most sounds are MPEG audio,
/// a few are raw PCM, and unused slots are empty sounds named "Blank".
/// </summary>
static class SdtFile
{
	public enum Encoding
	{
		PcmMono = 2,
		PcmStereo = 3,
		MpegMono = 36,
		MpegStereo = 37
	}

	public readonly record struct Entry( string Name, int Offset, int Size, int SampleRate, int BitsPerSample, Encoding Encoding )
	{
		public bool IsMpeg => Encoding is Encoding.MpegMono or Encoding.MpegStereo;
		public int Channels => Encoding is Encoding.PcmStereo or Encoding.MpegStereo ? 2 : 1;
	}

	const int HeaderSize = 40;

	/// <summary>The sounds of a bank that have data, in the order they are stored.</summary>
	public static List<Entry> ReadEntries( Stream stream )
	{
		var entries = new List<Entry>();
		Span<byte> header = stackalloc byte[HeaderSize];

		stream.ReadExactly( header[..4] );
		int count = BinaryPrimitives.ReadInt32LittleEndian( header );
		if ( count < 0 || (long)count * 4 > stream.Length )
			throw new InvalidDataException( "Bad sound bank" );

		var offsets = new byte[count * 4];
		stream.ReadExactly( offsets );

		for ( int i = 0; i < count; i++ )
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian( offsets.AsSpan( i * 4 ) );
			stream.Seek( offset, SeekOrigin.Begin );
			stream.ReadExactly( header );

			int headerSize = BinaryPrimitives.ReadInt32LittleEndian( header );
			int size = BinaryPrimitives.ReadInt32LittleEndian( header[4..] );
			if ( size <= 0 )
				continue;

			var encoding = (Encoding)header[27];
			if ( encoding is not (Encoding.PcmMono or Encoding.PcmStereo or Encoding.MpegMono or Encoding.MpegStereo) )
				continue;

			entries.Add( new Entry(
				ByteReader.FixedString( header.Slice( 8, 16 ) ),
				offset + headerSize,
				size,
				BinaryPrimitives.ReadUInt16LittleEndian( header[24..] ),
				header[26],
				encoding ) );
		}

		return entries;
	}
}
