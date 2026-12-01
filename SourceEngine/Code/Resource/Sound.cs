using System;

namespace Source1;

internal sealed class WavSoundLoader( string fullPath ) : ResourceLoader<SourceGameMount>
{
	protected override object Load() => FromWav( Path, Host, fullPath );

	internal static SoundFile FromWav( string name, SourceGameMount host, string path, int? channel = null )
	{
		var data = host.GetFileBytes( path );
		using var stream = new MemoryStream( data, writable: false );
		var wave = SourceWave.Read( stream, loadSentence: true );
		var options = new SoundFile.LoadOptions { Channel = channel };
		if ( wave.LoopEnd > wave.LoopStart )
		{
			options.LoopStart = wave.LoopStart;
			options.LoopEnd = wave.LoopEnd;
		}
		if ( wave.CorrectedFrames is { } frames )
		{
			data = data.AsSpan().ToArray();
			BitConverter.TryWriteBytes( data.AsSpan( wave.FactOffset, 4 ), frames );
		}
		if ( wave.MissingPadding is { Count: > 0 } padding )
		{
			var padded = new byte[data.Length + padding.Count];
			var start = 0;
			for ( var i = 0; i < padding.Count; i++ )
			{
				var end = padding[i];
				data.AsSpan( start, end - start ).CopyTo( padded.AsSpan( start + i ) );
				start = end;
			}
			data.AsSpan( start ).CopyTo( padded.AsSpan( start + padding.Count ) );
			BitConverter.TryWriteBytes( padded.AsSpan( 4, 4 ), padded.Length - 8 );
			data = padded;
		}
		var file = SoundFile.FromWav( name, data, options );
		if ( file.IsValid() && wave.Sentence is { } sentence )
		{
			sentence.Duration = wave.Duration;
			file.Subtitles = sentence.CreateSubtitles();
			if ( sentence.Phonemes.Length > 0 ) WaveSentence.BySound.AddOrUpdate( file, sentence );
		}
		if ( file.IsValid() && file.Subtitles is null && host.SpeechCaption( path ) is { } text )
			file.Subtitles = SubtitleTrack.FromText( text, wave.Duration );
		return file;
	}
}

internal sealed class Mp3SoundLoader( string fullPath ) : ResourceLoader<SourceGameMount>
{
	protected override object Load() => SoundFile.FromMp3( Path, Host.GetFileBytes( fullPath ) );
}

internal sealed class OggSoundLoader( string fullPath ) : ResourceLoader<SourceGameMount>
{
	protected override object Load() => SoundFile.FromOgg( Path, Host.GetFileBytes( fullPath ) );
}

internal static class SourceSoundEvents
{
	internal static SoundEvent Create( SourceGameMount host, SourceSoundDefinition definition, string contentRoot = "", bool ambient = false, int? channel = null )
	{
		var sounds = new List<SoundFile>();
		foreach ( var wave in Application.IsHeadless ? [] : definition.Waves )
		{
			// ^ stores close/far recordings and < stores front/rear recordings,
			// not ordinary left/right stereo. Use close/front until SoundEvent can
			// blend those authored layers by listener distance and source orientation.
			var sound = host.LoadContentSound( wave, contentRoot, channel ?? (definition.Encoding is WaveEncoding.DistanceVariant or WaveEncoding.Directional ? 0 : null) );
			if ( sound is null || !sound.IsValid )
				throw new InvalidOperationException( $"{definition.SourcePath}: wave '{wave}' could not be loaded." );
			sounds.Add( sound );
		}
		var distance = definition.AudibleDistance();
		var frames = definition.SampleFalloff( distance )
			.Select( frame => new Curve.Frame( frame.Time, frame.Value ) { Mode = Curve.HandleMode.Linear } ).ToArray();
		return new SoundEvent
		{
			UI = ambient,
			Sounds = sounds,
			Volume = new RangedFloat( definition.Volume.Min, definition.Volume.Max ),
			Pitch = new RangedFloat( definition.Pitch.Min, definition.Pitch.Max ),
			SelectionMode = SoundEvent.SoundSelectionMode.Random,
			ReverbEnabled = !definition.Dry,
			AirAbsorption = false,
			DistanceAttenuation = !ambient && definition.SoundLevel != 0,
			Distance = distance,
			FalloffMode = SoundFalloffMode.Curve,
			Falloff = new Curve( frames )
		};
	}
}
