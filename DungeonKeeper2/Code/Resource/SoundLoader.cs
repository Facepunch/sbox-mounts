namespace DungeonKeeper2;

/// <summary>
/// A sound from a sound bank. The MPEG ones are layer I and II streams, which the engine's MP3
/// decoder also reads.
/// </summary>
sealed class SoundLoader( string bankPath, SdtFile.Entry entry ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = Host.ReadFile( bankPath, entry.Offset, entry.Size );

		if ( entry.IsMpeg )
			return SoundFile.FromMp3( Path, data );

		return SoundFile.FromPcm( Path, data, new SoundFile.PcmOptions
		{
			Channels = entry.Channels,
			Rate = (uint)entry.SampleRate,
			Bits = entry.BitsPerSample
		} );
	}
}
