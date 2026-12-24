using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// CRI ADX, the Dreamcast's sound format: blocks of 18 bytes a channel, each a scale and 32 four-bit steps from what a
/// two-tap filter foresees. The filter follows from the header's high-pass frequency. All numbers are big-endian.
/// </summary>
static class Adx
{
	/// <summary>Sixteen-bit samples, the channels in turn.</summary>
	public static byte[] Decode( ReadOnlySpan<byte> data, out int channels, out int rate )
	{
		if ( data.Length < 20 || data[0] != 0x80 || data[4] != 3 || data[5] != 18 || data[6] != 4 ) throw new InvalidDataException( "Not a standard ADX sound" );
		int at = BinaryPrimitives.ReadUInt16BigEndian( data[2..] ) + 4;
		channels = data[7];
		rate = BinaryPrimitives.ReadInt32BigEndian( data[8..] );
		int samples = BinaryPrimitives.ReadInt32BigEndian( data[12..] );
		double a = Math.Sqrt( 2 ) - Math.Cos( 2 * Math.PI * BinaryPrimitives.ReadUInt16BigEndian( data[16..] ) / rate ), b = Math.Sqrt( 2 ) - 1;
		double c = (a - Math.Sqrt( (a + b) * (a - b) )) / b;
		int first = (int)Math.Floor( c * 2 * 4096 ), second = (int)Math.Floor( -c * c * 4096 );

		// Some files end before their count of samples does
		samples = Math.Min( samples, (data.Length - at) / (18 * channels) * 32 );
		var pcm = new byte[samples * channels * 2];
		Span<int> before = stackalloc int[2 * channels];
		for ( int start = 0; start < samples; start += 32 )
			for ( int ch = 0; ch < channels; ch++, at += 18 )
			{
				int scale = BinaryPrimitives.ReadUInt16BigEndian( data[at..] ) + 1;
				for ( int i = 0; i < 32 && start + i < samples; i++ )
				{
					int step = data[at + 2 + i / 2] >> (i % 2 == 0 ? 4 : 0) & 15;
					if ( step > 7 ) step -= 16;
					int s = Math.Clamp( step * scale + (first * before[2 * ch] + second * before[2 * ch + 1] >> 12), short.MinValue, short.MaxValue );
					before[2 * ch + 1] = before[2 * ch];
					before[2 * ch] = s;
					BinaryPrimitives.WriteInt16LittleEndian( pcm.AsSpan( ((start + i) * channels + ch) * 2 ), (short)s );
				}
			}
		return pcm;
	}
}
