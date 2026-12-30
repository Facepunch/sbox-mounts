using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.ChaosTheory;

internal sealed class VersusSoundLoader( VersusSound effect ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var stream = Host.Files.OpenRead( effect.File );
		stream.Position = effect.Offset;
		var pcm = new byte[effect.Size];
		stream.ReadExactly( pcm );
		var sound = SoundFile.FromPcm( Path, pcm, new SoundFile.PcmOptions { Channels = 1, Rate = effect.Rate, Bits = 16 } );
		sound?.Preload();
		return sound;
	}
}
