namespace UnrealEngine5;

internal sealed class SoundLoader( Wwise.Media media ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var wem = new Wwise.Wem( Host.Pak.Read( media.File, media.Offset, media.Size ) );
		return SoundFile.FromOgg( Path, wem.ToOgg(), new SoundFile.LoadOptions
		{
			LoopStart = wem.LoopStart,
			LoopEnd = wem.LoopEnd
		} );
	}
}
