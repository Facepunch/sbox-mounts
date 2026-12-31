using System;

namespace FromSoftware;

/// <summary>
/// A file of the game without its compression, for addons that read what this mount does not convert. It is given as a function that
/// reads the bytes, as the engine keeps whatever is loaded for as long as the game is mounted, and some of these are large.
/// </summary>
class RawFileLoader( string file ) : ResourceLoader<GameMount>
{
	protected override object Load() => new Func<byte[]>( Read );

	byte[] Read()
	{
		using var data = Host.OpenArchive( file );
		return data.Slice( 0, data.Length ).ToArray();
	}
}
