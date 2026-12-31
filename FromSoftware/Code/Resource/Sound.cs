namespace FromSoftware;

/// <summary>A recording from an FSB4 bank.</summary>
class SoundLoader( string bank, Fsb.Sample sample ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var bytes = new byte[sample.Size];
		using ( var stream = Host.OpenFile( bank ) )
		{
			stream.Position = sample.Offset;
			stream.ReadExactly( bytes );
		}

		// Only music and the like say where they go on once they end
		SoundFile.LoadOptions? options = sample.LoopStart > 0 ? new() { Loop = true, LoopStart = sample.LoopStart } : null;
		return SoundFile.FromMp3( Path, Fsb.Unpack( bytes ), options );
	}
}
