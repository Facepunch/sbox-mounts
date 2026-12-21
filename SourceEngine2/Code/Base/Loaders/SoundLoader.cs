using Sandbox;
using Sandbox.Mounting;
using System;
using System.Buffers.Binary;
using System.IO;

namespace SourceEngine2.Base;

sealed class SoundLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load()
	{
		if ( Application.IsHeadless || content.Read( file ) is not { } bytes ) return null;

		// Mixer graphs and procedural voice containers share the extension but have no sample stream.
		if ( BinaryPrimitives.TryReadUInt32LittleEndian( bytes, out var headerSize ) && headerSize == bytes.Length ) return null;

		var sound = CompiledSound.Read( bytes );
		if ( sound.Format != SoundFormat.Opus ) return sound.Create( Path );

		// Each pair is a byte offset and a frame offset. The last pair marks the end.
		var seek = sound.SeekTable;
		int count = seek.Length / 2 - 1;
		if ( count is < 1 or > CompiledSound.MaxOpusPackets || seek.Length % 2 != 0 || seek[0] != 0 || seek[^2] != sound.Samples.Length )
			throw new InvalidDataException( "Invalid Opus seek table" );

		if ( !BinaryPrimitives.TryReadInt32LittleEndian( sound.WaveHeader, out var skip ) || skip < 0 )
			throw new InvalidDataException( "Invalid Opus pre-skip" );

		var packets = new ReadOnlyMemory<byte>[count];
		for ( int i = 0; i < packets.Length; i++ )
		{
			var start = seek[i * 2];
			var end = seek[i * 2 + 2];
			if ( end <= start || end > sound.Samples.Length ) throw new InvalidDataException( "Invalid Opus packet range" );
			packets[i] = sound.Samples.Slice( (int)start, (int)(end - start) );
		}

		return sound.CreateFromOpusPackets( Path, packets, skip );
	}
}
