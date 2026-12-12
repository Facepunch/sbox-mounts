namespace IdTech3.jedi;

internal static class JediAudio
{
	/// <summary>Some original MP3s advertise zero frames in their Xing header. Skip that metadata frame.</summary>
	public static Span<byte> Mp3Payload( byte[] bytes )
	{
		if ( bytes.Length < 48 || bytes[0] != 0xff || (bytes[1] & 0xfe) != 0xfa )
			return bytes;
		int bitrateIndex = bytes[2] >> 4;
		int sampleRateIndex = (bytes[2] >> 2) & 3;
		int[] bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
		int[] sampleRates = [44100, 48000, 32000];
		if ( bitrateIndex == 0 || bitrateIndex >= bitrates.Length || sampleRateIndex >= sampleRates.Length )
			return bytes;
		int frameSize = 144000 * bitrates[bitrateIndex] / sampleRates[sampleRateIndex] + ((bytes[2] >> 1) & 1);
		int sideInfo = (bytes[3] & 0xc0) == 0xc0 ? 17 : 32;
		int offset = 4 + sideInfo + ((bytes[1] & 1) == 0 ? 2 : 0);
		if ( offset + 12 > bytes.Length || frameSize <= offset + 12 || frameSize + 4 > bytes.Length )
			return bytes;
		bool xing = bytes.AsSpan( offset, 4 ).SequenceEqual( "Xing"u8 ) || bytes.AsSpan( offset, 4 ).SequenceEqual( "Info"u8 );
		bool hasFrames = (bytes[offset + 7] & 1) != 0;
		bool empty = bytes.AsSpan( offset + 8, 4 ).SequenceEqual( new byte[4] );
		bool nextFrame = bytes[frameSize] == 0xff && (bytes[frameSize + 1] & 0xe0) == 0xe0;
		return xing && hasFrames && empty && nextFrame ? bytes.AsSpan( frameSize ) : bytes;
	}
}
