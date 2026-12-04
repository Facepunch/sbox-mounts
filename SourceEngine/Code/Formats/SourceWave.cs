using System;

namespace Source1;

/// <summary>Reads timing from the wave without decoding its audio on the dedicated server.</summary>
internal sealed class SourceWave
{
	internal float Duration { get; private set; }
	internal int LoopStart { get; private set; }
	internal int LoopEnd { get; private set; }
	internal int FactOffset { get; private set; }
	internal uint? CorrectedFrames { get; private set; }
	internal List<int> MissingPadding { get; private set; }
	internal WaveSentence Sentence { get; private set; }

	internal static SourceWave Read( Stream stream, bool loadSentence )
	{
		var wave = new SourceWave();
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, leaveOpen: true );
		int rate = 0, frameSize = 0, samplesPerBlock = 1, dataSize = 0;
		uint? declaredFrames = null;
		for ( long at = 12; at + 8 <= stream.Length; )
		{
			stream.Position = at;
			var chunk = reader.ReadUInt32();
			int length = reader.ReadInt32();
			if ( length < 0 || length > stream.Length - at - 8 ) break;
			var chunkEnd = at + 8L + length;
			at = chunkEnd + (length & 1);
			switch ( chunk )
			{
				case 0x20746d66 when length >= 16: // fmt
					int codec = reader.ReadUInt16();
					reader.ReadUInt16();
					rate = reader.ReadInt32();
					reader.ReadInt32();
					frameSize = reader.ReadUInt16();
					if ( codec == 2 && length >= 22 )
					{
						stream.Position += 4;
						samplesPerBlock = reader.ReadUInt16();
					}
					break;
				case 0x74636166 when length >= 4: // fact
					wave.FactOffset = checked((int)stream.Position);
					declaredFrames = reader.ReadUInt32();
					break;
				case 0x61746164: // data
					dataSize = length;
					break;
				case 0x54414456 when loadSentence: // VDAT
					wave.Sentence = WaveSentence.Read( reader.ReadBytes( length ) );
					break;
				case 0x6c706d73 when loadSentence && length >= 60: // smpl
					stream.Position += 28;
					if ( reader.ReadUInt32() == 0 ) break;
					stream.Position += 8;
					if ( reader.ReadUInt32() != 0 ) break;
					uint start = reader.ReadUInt32(), end = reader.ReadUInt32();
					if ( start <= end && end < int.MaxValue )
						(wave.LoopStart, wave.LoopEnd) = ((int)start, (int)end + 1);
					break;
			}
			// Some Source exports omit the pad before the next RIFF chunk, including LIST and ovwf.
			if ( (length & 1) != 0 && !HasChunkAt( reader, at ) && HasChunkAt( reader, chunkEnd ) )
			{
				(wave.MissingPadding ??= []).Add( checked((int)chunkEnd) );
				at = chunkEnd;
			}
		}
		if ( rate <= 0 || frameSize <= 0 ) return wave;
		long available = (long)(dataSize / frameSize) * samplesPerBlock;
		// Some shipped MS ADPCM headers count more samples than the complete blocks contain.
		if ( samplesPerBlock > 1 && dataSize > 0 && dataSize % frameSize == 0 && declaredFrames > available )
			wave.CorrectedFrames = (uint)available;
		wave.Duration = (wave.CorrectedFrames ?? declaredFrames ?? available) / (float)rate;
		return wave;
	}

	static bool HasChunkAt( BinaryReader reader, long offset )
	{
		var stream = reader.BaseStream;
		if ( offset + 8 > stream.Length ) return false;
		stream.Position = offset;
		var id = reader.ReadUInt32();
		for ( var i = 0; i < 4; i++, id >>= 8 )
			if ( (id & 0xff) is < 32 or > 126 ) return false;
		return reader.ReadUInt32() <= stream.Length - offset - 8;
	}
}
