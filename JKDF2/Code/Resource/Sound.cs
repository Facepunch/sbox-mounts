using System;

namespace SithEngine;

public sealed class WavSoundLoader( Sith.GobEntry entry ) : ResourceLoader<SithMount>
{
	protected override object Load()
	{
		var bytes = entry.ReadBytes();
		return SoundFile.FromWav( Path, bytes, new SoundFile.LoadOptions { Loop = false } );
	}
}

public sealed class OggMusicLoader( string filePath ) : ResourceLoader<SithMount>
{
	protected override object Load()
	{
		var bytes = Host.FileSystem.ReadAllBytes( filePath ).ToArray();
		return SoundFile.FromOgg( Path, bytes );
	}
}
