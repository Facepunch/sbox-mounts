using Sandbox;
using Sandbox.Mounting;

namespace BlueCastle;

internal sealed class EffectLoader( EffectBank.Sample sample ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var stream = Host.Files.OpenRead( sample.Bank.File );
		var pcm = sample.Bank.Decode( stream, sample );
		var sound = SoundFile.FromPcm( Path, pcm, new SoundFile.PcmOptions { Channels = sample.Channels, Rate = sample.Rate, Bits = 16 } );
		sound?.Preload();
		return sound;
	}
}
