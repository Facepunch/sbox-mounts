using Doom.Wad;

namespace Doom;

public sealed class SoundLoader( DmxSound sound ) : ResourceLoader<GameMount>
{
	protected override object Load() => SoundFile.FromPcm( Path, sound.Samples, new SoundFile.PcmOptions { Rate = (uint)sound.SampleRate, Bits = 8 } );
}

/// <summary>A sound event wrapping one DMX sound, so components can play it.</summary>
public sealed class SoundEventLoader( string soundFile ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( Application.IsHeadless ) return new SoundEvent();
		var sample = SoundFile.Load( soundFile );
		return sample is null ? null : new SoundEvent { Sounds = [sample] };
	}
}
