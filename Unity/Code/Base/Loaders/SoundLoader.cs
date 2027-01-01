namespace Unity;

internal sealed class SoundLoader( ObjectRef asset ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( AudioData.IsVorbis( asset ) )
			return SoundFile.FromOgg( Path, AudioData.ReadVorbis( Host.Data, asset, out var loadOptions ), loadOptions );
		var pcm = AudioData.ReadPcm( Host.Data, asset, out var options );
		return SoundFile.FromPcm( Path, pcm, options );
	}
}
