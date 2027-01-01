namespace GoldSrc;

using System;
using System.Buffers.Binary;

class WavSoundLoader( string fullPath ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = Host.ReadContent( fullPath );
		// Some effects have a .wav extension but contain an Ogg stream.
		var sound = data.AsSpan().StartsWith( "OggS"u8 ) ? SoundFile.FromOgg( Path, data ) : LoadWave( data );
		if ( sound.IsValid() ) Host.ApplySoundCaptions( sound, fullPath );
		return sound;
	}

	SoundFile LoadWave( byte[] data )
	{
		FixRiffPadding( data );
		data = PadPackedRiff( data );
		var pcm = ConvertPcm24( data, out var options );
		return pcm.IsEmpty ? SoundFile.FromWav( Path, data ) : SoundFile.FromPcm( Path, pcm, options );
	}

	// Cry of Fear and Sven Co-op ship 24-bit effects. Pass the converted samples straight
	// to the mixer instead of rebuilding a 16-bit WAV for FromWav to unpack again.
	static Span<byte> ConvertPcm24( Span<byte> data, out SoundFile.PcmOptions options )
	{
		options = default;
		if ( data.Length < 12 || !data.StartsWith( "RIFF"u8 ) || !data[8..].StartsWith( "WAVE"u8 ) )
			return default;

		Span<byte> format = default, samples = default;
		int loopStart = -1, loopLength = 0;
		for ( var offset = 12; offset <= data.Length - 8; )
		{
			var header = data[offset..];
			var size = BinaryPrimitives.ReadUInt32LittleEndian( header[4..] );
			if ( size > header.Length - 8 ) return default;
			var chunk = header.Slice( 8, (int)size );

			if ( header.StartsWith( "fmt "u8 ) )
			{
				if ( size < 16 || BinaryPrimitives.ReadUInt16LittleEndian( chunk ) != 1 ||
					BinaryPrimitives.ReadUInt16LittleEndian( chunk[14..] ) != 24 ) return default;

				format = chunk;
			}
			else if ( header.StartsWith( "data"u8 ) )
				samples = chunk;
			// GoldSrc loops use the first cue's frame offset and an optional LIST marker length.
			else if ( header.StartsWith( "cue "u8 ) && size >= 28 && loopStart < 0 )
				loopStart = BinaryPrimitives.ReadInt32LittleEndian( chunk[24..] );
			else if ( header.StartsWith( "LIST"u8 ) && size >= 24 && loopStart >= 0 && chunk[20..].StartsWith( "mark"u8 ) )
				loopLength = BinaryPrimitives.ReadInt32LittleEndian( chunk[16..] );

			offset += 8 + (int)size;
			if ( (size & 1) != 0 && offset < data.Length ) offset++;
		}

		if ( format.IsEmpty || samples.IsEmpty ) return default;
		int channels = BinaryPrimitives.ReadUInt16LittleEndian( format[2..] );
		var rate = BinaryPrimitives.ReadUInt32LittleEndian( format[4..] );
		if ( rate == 0 || channels is < 1 or > byte.MaxValue || samples.Length % (channels * 3) != 0 ) return default;

		// The mixer stores Hz in a ushort. Halving keeps 96/192 kHz at 48 kHz and 88.2 kHz at 44.1 kHz.
		int step = 1;
		while ( rate > ushort.MaxValue )
		{
			rate /= 2;
			step *= 2;
		}

		int frames = samples.Length / (channels * 3);
		if ( loopStart < 0 || loopStart >= frames ) loopStart = -1;
		options = new SoundFile.PcmOptions
		{
			Channels = channels,
			Rate = rate,
			LoopStart = loopStart < 0 ? -1 : loopStart / step,
			LoopEnd = loopStart >= 0 && loopLength > 0 && loopLength <= frames - loopStart
				? (loopStart + loopLength + step - 1) / step : 0
		};

		return ReducePcm24( samples, channels, frames, step );
	}

	static Span<byte> ReducePcm24( Span<byte> samples, int channels, int frames, int step )
	{
		int written = 0;
		for ( int first = 0; first < frames; first += step )
		{
			int count = Math.Min( step, frames - first );
			for ( int channel = 0; channel < channels; channel++ )
			{
				// Average before reducing the bit depth. The smaller output fits in the input buffer.
				long sum = 0;
				for ( int i = 0; i < count; i++ )
				{
					int at = ((first + i) * channels + channel) * 3;
					sum += (BinaryPrimitives.ReadInt16LittleEndian( samples[(at + 1)..] ) << 8) | samples[at];
				}
				BinaryPrimitives.WriteInt16LittleEndian( samples[written..], (short)((sum / count) >> 8) );
				written += sizeof( short );
			}
		}

		return samples[..written];
	}

	static void FixRiffPadding( Span<byte> data )
	{
		if ( data.Length < 20 || !data.StartsWith( "RIFF"u8 ) || !data[8..].StartsWith( "WAVE"u8 ) ) return;
		var declaredEnd = (long)BinaryPrimitives.ReadUInt32LittleEndian( data[4..] ) + 8;
		if ( declaredEnd != data.Length - 1 || data[^1] != 0 ) return;

		long offset = 12;
		while ( offset + 8 <= declaredEnd )
		{
			var size = BinaryPrimitives.ReadUInt32LittleEndian( data[((int)offset + 4)..] );
			var end = offset + 8 + size;
			// Some GoldSrc samples include the last chunk's pad byte but omit it from the RIFF size.
			if ( end == declaredEnd && (size & 1) != 0 )
				BinaryPrimitives.WriteUInt32LittleEndian( data[4..], (uint)(data.Length - 8) );
			offset = end + (size & 1);
		}
	}

	// Some GoldSrc WAVs pack odd-sized chunks directly before the next header.
	static byte[] PadPackedRiff( byte[] data )
	{
		if ( data.Length < 20 || !data.AsSpan().StartsWith( "RIFF"u8 ) || !data.AsSpan( 8 ).StartsWith( "WAVE"u8 ) )
			return data;

		// Editors sometimes append tags outside the declared RIFF or mix padded and
		// packed metadata. Keep only complete chunks through the last valid sample.
		long end = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 4 ) ) + 8L;
		if ( end >= 20 && end < data.Length && CountOddChunks( data.AsSpan( 0, (int)end ), padded: true ).HasValue )
			return data[..(int)end];
		if ( end != data.Length || CountOddChunks( data, padded: true ).HasValue ) return data;

		if ( CountOddChunks( data, padded: false ) is not { } padding || padding == 0 )
		{
			// Some trailing editor tags cannot be traversed even with padding.
			// Only discard them after a complete format and data chunk.
			bool hasFormat = false;
			for ( long offset = 12; offset + 8 <= end; )
			{
				var chunk = data.AsSpan( (int)offset );
				uint size = BinaryPrimitives.ReadUInt32LittleEndian( chunk[4..] );
				long next = offset + 8 + size;
				if ( next > end ) break;
				hasFormat |= chunk.StartsWith( "fmt "u8 ) && size >= 16;
				if ( hasFormat && chunk.StartsWith( "data"u8 ) && size > 0 )
				{
					var samples = data[..(int)next];
					BinaryPrimitives.WriteUInt32LittleEndian( samples.AsSpan( 4 ), (uint)(samples.Length - 8) );
					return samples;
				}
				offset = next + (size & 1);
			}
			return data;
		}

		var aligned = new byte[checked(data.Length + padding)];
		data.AsSpan( 0, 12 ).CopyTo( aligned );
		BinaryPrimitives.WriteUInt32LittleEndian( aligned.AsSpan( 4 ), (uint)(aligned.Length - 8) );
		var destination = 12;
		for ( var source = 12; source < data.Length; )
		{
			var size = (int)BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( source + 4 ) );
			var length = 8 + size;
			data.AsSpan( source, length ).CopyTo( aligned.AsSpan( destination ) );
			source += length;
			destination += length + (size & 1);
		}
		return aligned;
	}

	static int? CountOddChunks( ReadOnlySpan<byte> data, bool padded )
	{
		var odd = 0;
		var hasFormat = false;
		var hasSamples = false;
		long offset = 12;
		while ( offset + 8 <= data.Length )
		{
			var header = data[(int)offset..];
			var size = BinaryPrimitives.ReadUInt32LittleEndian( header[4..] );
			var end = offset + 8 + size;
			if ( end > data.Length ) return default;
			hasFormat |= header.StartsWith( "fmt "u8 ) && size >= 16;
			hasSamples |= header.StartsWith( "data"u8 ) && size > 0;
			odd += (int)(size & 1);
			offset = end + (padded ? size & 1 : 0);
		}
		return offset == data.Length && hasFormat && hasSamples ? odd : null;
	}

}

internal static class GoldSrcSoundEvents
{
	private static readonly Curve LinearFalloff = new(
		new Curve.Frame( 0f, 1f ) { Mode = Curve.HandleMode.Linear },
		new Curve.Frame( 1f, 0f ) );

	internal const float Normal = 0.8f;
	internal const float Idle = 2f;

	static float Range( float attenuation ) => attenuation > 0 ? 1000f / attenuation : float.MaxValue;

	internal static SoundHandle Play( SoundFile sound, Vector3 position, float volume = 1, float pitch = 1, float attenuation = Normal )
	{
		if ( sound is null ) return default;
		var handle = Sound.PlayFile( sound, volume, pitch );
		if ( handle.IsValid() )
		{
			handle.Position = position;
			handle.DistanceAttenuation = attenuation > 0;
			handle.Distance = Range( attenuation );
			handle.Falloff = LinearFalloff;
			handle.OcclusionEnabled = attenuation > 0;
			handle.AirAbsorption = false;
		}
		return handle;
	}

	internal static void Follow( SoundHandle handle, GameObject source )
	{
		if ( !handle.IsValid() || !source.IsValid() ) return;
		handle.Position = source.WorldPosition;
		handle.Parent = source;
		handle.LocalTransform = Transform.Zero;
		handle.FollowParent = true;
	}

	internal static void SetListenerLocal( SoundHandle handle )
	{
		if ( !handle.IsValid() ) return;
		handle.SpacialBlend = 0;
		handle.DopplerScale = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		handle.ReverbEnabled = true;
	}

	internal static SoundEvent Create( SoundFile[] sounds, float volume, float attenuation )
	{
		var attenuated = attenuation > 0f;
		return new SoundEvent
		{
			Sounds = [.. sounds],
			SelectionMode = SoundEvent.SoundSelectionMode.Random,
			Volume = volume,
			DistanceAttenuation = attenuated,
			Distance = Range( attenuation ),
			FalloffMode = SoundFalloffMode.Curve,
			Falloff = LinearFalloff,
			OcclusionEnabled = attenuated,
			AirAbsorption = false
		};
	}
}
