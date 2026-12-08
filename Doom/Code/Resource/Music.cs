using Doom.Wad;
using System;

namespace Doom;

internal sealed class MusicLoader : ResourceLoader<GameMount>
{
	private delegate SoundFile Decode( string path, Span<byte> data, SoundFile.LoadOptions? options );
	private readonly Decode decode;
	private readonly Lump track;

	private MusicLoader( Lump track, Decode decode ) => (this.track, this.decode) = (track, decode);

	internal static MusicLoader From( Lump track )
	{
		if ( track.Size < 12 ) return null;
		Span<byte> header = stackalloc byte[12];
		track.Wad.ReadExactly( track.Offset, header );
		if ( header.StartsWith( "OggS"u8 ) ) return new( track, SoundFile.FromOgg );
		if ( header.StartsWith( "RIFF"u8 ) && header[8..].SequenceEqual( "WAVE"u8 ) ) return new( track, SoundFile.FromWav );
		if ( header.StartsWith( "ID3"u8 ) || IsMp3Frame( header ) ) return new( track, SoundFile.FromMp3 );
		return null;
	}

	// MPEG sync and Layer III, with a defined version, bitrate index and sample rate.
	private static bool IsMp3Frame( ReadOnlySpan<byte> h ) => h[0] == 0xff && (h[1] & 0xe6) == 0xe2 &&
		(h[1] & 0x18) != 0x08 && (h[2] >> 4) != 15 && (h[2] & 0x0c) != 0x0c;

	protected override object Load() => decode( Path, track.ReadAllBytes(), new SoundFile.LoadOptions { Loop = true } );
}
