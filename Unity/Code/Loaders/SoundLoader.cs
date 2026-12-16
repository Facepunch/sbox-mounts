namespace Unity;

internal sealed class SoundLoader( ObjectRef asset ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = new AudioData( Host.Data, asset, Host.VorbisHeaders );
		return data.Ogg is not null
			? SoundFile.FromOgg( Path, data.Ogg )
			: SoundFile.FromPcm( Path, data.Pcm, new SoundFile.PcmOptions
			{
				Channels = data.Channels,
				Rate = (uint)data.Rate,
				Bits = 16,
				Loop = data.Loop is not null,
				LoopStart = data.Loop?.Start ?? 0,
				LoopEnd = data.Loop?.End ?? 0
			} );
	}
}
