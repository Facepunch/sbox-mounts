using PerfectDark.Formats;

namespace PerfectDark;

/// <summary>One sound effect from the cartridge's sample bank, unpacked to plain 16-bit samples.</summary>
internal sealed class EffectLoader( PdSoundInfo info ) : ResourceLoader<GameMount>
{
	/// <summary>Weapons and the like want a sound as an event, which says how it carries: offered as "play.sound" under the sound.</summary>
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		return name == "play.sound" ? new Event() : null;
	}

	sealed class Event : ResourceLoader<GameMount>
	{
		protected override object Load() => Loading.Try( Path, () =>
		{
			var sound = new SoundEvent { DistanceAttenuation = true, Distance = 3000 };
			if ( Application.IsHeadless ) return sound;
			if ( SoundFile.Load( Parent.Path ) is not { } sample ) return null;
			sound.Sounds = [sample];
			return sound;
		} );
	}

	protected override object Load() => Loading.Try( Path, Build );

	object Build()
	{
		PdSound sound;
		try
		{
			sound = Host.Effects.Decode( info );
		}
		catch ( InvalidDataException e )
		{
			Log.Warning( $"{Path}: {e.Message}" );
			return null;
		}

		if ( sound.Samples.Length == 0 ) return null;

		var bytes = new byte[sound.Samples.Length * 2];
		for ( int i = 0; i < sound.Samples.Length; i++ )
		{
			bytes[i * 2] = (byte)sound.Samples[i];
			bytes[i * 2 + 1] = (byte)(sound.Samples[i] >> 8);
		}

		var options = new SoundFile.PcmOptions
		{
			Channels = 1,
			Bits = 16,
			Rate = (uint)System.Math.Max( info.NaturalRate( PdRomLayout.OutputRate ), 1000 ),
			Loop = sound.LoopStart >= 0,
			LoopStart = sound.LoopStart,
			LoopEnd = sound.LoopStart >= 0 ? sound.LoopEnd : 0,
		};
		return SoundFile.FromPcm( Path, bytes, options );
	}
}

/// <summary>A line of speech. The cartridge stores these as MP3 audio, which s&box reads as it is.</summary>
internal sealed class SpeechLoader( int file ) : ResourceLoader<GameMount>
{
	protected override object Load() => Loading.Try( Path, Build );

	object Build()
	{
		var bytes = Host.Rom.RawFile( file ).ToArray();
		return bytes.Length < 4 ? null : SoundFile.FromMp3( Path, bytes, null );
	}
}

/// <summary>
/// A song. The cartridge holds notes and instrument samples rather than recordings, so the song is
/// played through a small synthesiser when it is first asked for.
/// </summary>
internal sealed class MusicLoader( int index ) : ResourceLoader<GameMount>
{
	/// <summary>Seven minutes covers the longest song; anything past it is cut.</summary>
	const double LongestSong = 420;

	protected override object Load() => Loading.Try( Path, Build );

	object Build()
	{
		PdRendered sound;
		try
		{
			if ( Host.Songs.Read( index ) is not { } data ) return null;
			var song = PdSequenceReader.Read( data );
			sound = PdSynth.Render( song, Host.Instruments, PdRomLayout.OutputRate, PdRomLayout.MusicBankRate, LongestSong );
		}
		catch ( InvalidDataException e )
		{
			Log.Warning( $"{Path}: {e.Message}" );
			return null;
		}

		var bytes = new byte[sound.Stereo.Length * 2];
		for ( int i = 0; i < sound.Stereo.Length; i++ )
		{
			bytes[i * 2] = (byte)sound.Stereo[i];
			bytes[i * 2 + 1] = (byte)(sound.Stereo[i] >> 8);
		}

		var options = new SoundFile.PcmOptions { Channels = 2, Bits = 16, Rate = (uint)sound.Rate, Loop = sound.Loops };
		return SoundFile.FromPcm( Path, bytes, options );
	}
}
