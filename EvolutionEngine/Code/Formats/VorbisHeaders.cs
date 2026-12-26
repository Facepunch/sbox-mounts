using System;
using System.Buffers.Binary;

namespace EvolutionEngine.Formats;

/// <summary>
/// The headers that a Vorbis decoder needs before the first packet. All sounds share a few of them, so the game has them in its
/// program instead of in its sounds.
/// </summary>
internal sealed class VorbisHeaders
{
	const int IdentificationSize = 30;

	/// <summary>The program has several headers for some formats. These are the bitrates of those that the sounds were made with.</summary>
	static readonly Dictionary<(int Rate, int Channels), int> Bitrates = new()
	{
		[(32000, 1)] = 82000,
		[(32000, 2)] = 135000,
		[(44100, 1)] = 147000,
		[(44100, 2)] = 278400
	};

	readonly Dictionary<(int Rate, int Channels), (byte[] Identification, byte[] Setup)> _headers = [];

	public VorbisHeaders( ReadOnlySpan<byte> program )
	{
		for ( int next; (next = program.IndexOf( "\u0001vorbis"u8 )) >= 0; program = program[(next + 1)..] )
		{
			var found = program[next..];
			if ( found.Length < IdentificationSize ) break;
			var format = (BinaryPrimitives.ReadInt32LittleEndian( found[12..] ), (int)found[11]);
			if ( BinaryPrimitives.ReadInt32LittleEndian( found[20..] ) != Bitrates.GetValueOrDefault( format, -1 ) ) continue;

			int setup = found.IndexOf( "\u0005vorbis"u8 );
			if ( setup < 0 ) break;
			// The next header follows, so this is a bit too long. Decoders stop at the end of the setup.
			int size = found[setup..].IndexOf( "\u0001vorbis"u8 );
			if ( size < 0 ) continue;
			_headers[format] = (found[..IdentificationSize].ToArray(), found.Slice( setup, size ).ToArray());
		}
	}

	/// <summary>Puts the packets of a sound in an Ogg file.</summary>
	public byte[] ToOgg( SoundData sound )
	{
		if ( !_headers.TryGetValue( (sound.SampleRate, sound.Channels), out var headers ) )
			throw new NotSupportedException( $"The game has no Vorbis headers for {sound.Channels} channels at {sound.SampleRate} Hz" );
		// A comment header without a vendor or comments.
		byte[] comment = [3, .. "vorbis"u8, 0, 0, 0, 0, 0, 0, 0, 0, 1];
		return Ogg.Write( [headers.Identification, comment, headers.Setup, .. sound.Packets], [0, 0, 0, .. sound.Positions] );
	}
}
