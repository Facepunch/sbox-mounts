namespace GoldSrc;

using System;
using System.Buffers.Binary;

class WavSoundLoader( string fullPath ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = Host.ReadContent( fullPath ).ToArray();
		FixRiffPadding( data );
		var sound = SoundFile.FromWav( Path, ConvertPcm24( PadPackedRiff( data ) ) );
		if ( sound.IsValid() ) HalfLife.VoiceCaptions.Apply( sound, fullPath );
		return sound;
	}

	// Cry of Fear ships 24-bit PCM for its high-quality effects. The sound engine's WAV
	// playback accepts 8- or 16-bit PCM. Keep the original channels, rate and loop cues.
	static byte[] ConvertPcm24( byte[] data )
	{
		if ( data.Length < 12 || !data.AsSpan().StartsWith( "RIFF"u8 ) || !data.AsSpan( 8 ).StartsWith( "WAVE"u8 ) )
			return data;

		int formatOffset = 0, samplesOffset = 0, samplesSize = 0;
		for ( var offset = 12; offset <= data.Length - 8; )
		{
			var header = data.AsSpan( offset );
			var size = BinaryPrimitives.ReadUInt32LittleEndian( header[4..] );
			var end = (long)offset + 8 + size;
			if ( end > data.Length ) return data;

			if ( header.StartsWith( "fmt "u8 ) && size >= 16 )
				formatOffset = offset + 8;
			else if ( header.StartsWith( "data"u8 ) )
			{
				samplesOffset = offset + 8;
				samplesSize = (int)size;
			}
			offset = (int)Math.Min( data.Length, end + (size & 1) );
		}

		if ( formatOffset == 0 || samplesSize == 0 ) return data;
		var format = data.AsSpan( formatOffset, 16 );
		if ( BinaryPrimitives.ReadUInt16LittleEndian( format ) != 1 ||
			BinaryPrimitives.ReadUInt16LittleEndian( format[14..] ) != 24 ) return data;

		var channels = BinaryPrimitives.ReadUInt16LittleEndian( format[2..] );
		if ( channels == 0 || channels > ushort.MaxValue / sizeof( short ) || samplesSize % (channels * 3) != 0 ) return data;
		var frameSize = (ushort)(channels * sizeof( short ));
		var rate = BinaryPrimitives.ReadUInt32LittleEndian( format[4..] );
		BinaryPrimitives.WriteUInt32LittleEndian( format[8..], rate * frameSize );
		BinaryPrimitives.WriteUInt16LittleEndian( format[12..], frameSize );
		BinaryPrimitives.WriteUInt16LittleEndian( format[14..], 16 );

		var samplesEnd = samplesOffset + samplesSize;
		var destination = samplesOffset;
		for ( var source = samplesOffset; source < samplesEnd; source += 3 )
		{
			// Retain the high two bytes of each signed little-endian sample.
			data[destination++] = data[source + 1];
			data[destination++] = data[source + 2];
		}
		var convertedSize = destination - samplesOffset;
		var tail = data.AsSpan( (int)Math.Min( data.Length, (long)samplesEnd + (samplesSize & 1) ) );
		tail.CopyTo( data.AsSpan( destination ) );
		Array.Resize( ref data, destination + tail.Length );
		BinaryPrimitives.WriteUInt32LittleEndian( data.AsSpan( samplesOffset - 4 ), (uint)convertedSize );
		BinaryPrimitives.WriteUInt32LittleEndian( data.AsSpan( 4 ), (uint)(data.Length - 8) );
		return data;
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
		data = TrimRiffTail( data );

		if ( data.Length < 20 || !data.AsSpan().StartsWith( "RIFF"u8 ) || !data.AsSpan( 8 ).StartsWith( "WAVE"u8 ) ||
			(long)BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 4 ) ) + 8 != data.Length ||
			CountOddChunks( data, padded: true ).HasValue ||
			CountOddChunks( data, padded: false ) is not { } padding || padding == 0 )
			return data;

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

	// Some GoldSrc WAVs carry editor metadata beyond the declared RIFF container.
	static byte[] TrimRiffTail( byte[] data )
	{
		if ( data.Length < 20 || !data.AsSpan().StartsWith( "RIFF"u8 ) || !data.AsSpan( 8 ).StartsWith( "WAVE"u8 ) )
			return data;

		var declaredEnd = (long)BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 4 ) ) + 8;
		if ( declaredEnd < 20 || declaredEnd >= data.Length ) return data;

		var riff = data.AsSpan( 0, (int)declaredEnd );
		return CountOddChunks( riff, padded: true ).HasValue || CountOddChunks( riff, padded: false ).HasValue
			? riff.ToArray()
			: data;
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
			if ( end > data.Length ) return null;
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
		if ( sound is null ) return null;
		var handle = Sound.PlayFile( sound, volume, pitch );
		if ( handle.IsValid() )
		{
			handle.Position = position;
			handle.DistanceAttenuation = attenuation > 0;
			handle.Distance = Range( attenuation );
			handle.Falloff = LinearFalloff;
			handle.OcclusionEnabled = false;
			handle.AirAbsorption = false;
		}
		return handle;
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
			OcclusionEnabled = false,
			AirAbsorption = false
		};
	}
}
