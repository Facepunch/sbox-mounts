using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

/// <summary>One of the game's sound effects (SoundData/adx), some of which go round and round.</summary>
sealed class AdxLoader( string file, bool loop ) : ResourceLoader<CrazyTaxiMount>
{
	protected override object Load()
	{
		var pcm = Adx.Decode( Host.File( file ), out int channels, out int rate );
		return SoundFile.FromPcm( Path, pcm, new SoundFile.PcmOptions { Channels = channels, Rate = (uint)rate, Bits = 16, Loop = loop } );
	}
}
