using System;
using System.Buffers.Binary;

namespace EvolutionEngine.Formats;

internal enum SoundCodec
{
	Pcm = 0,
	Opus = 7,
	Vorbis = 8
}

/// <summary>
/// A recording. H. has its format. The audio is in B., and long recordings continue in F. Vorbis has a table of its packets in
/// front, and some files start with a curve of their volume.
/// </summary>
internal sealed class SoundData
{
	public SoundCodec Codec { get; private init; }
	public int SampleRate { get; private init; }
	public int BitsPerSample { get; private init; }
	public int Channels { get; private init; }
	/// <summary>The audio of Opus and Vorbis.</summary>
	public ReadOnlyMemory<byte>[] Packets { get; private init; } = [];
	/// <summary>How many samples there are up to the end of each Vorbis packet.</summary>
	public long[] Positions { get; private init; } = [];
	/// <summary>The samples of PCM.</summary>
	public byte[] Samples { get; private init; }

	public static SoundData Read( ReadOnlySpan<byte> header, byte[] body, byte[] rest )
	{
		var reader = new AssetReader( header );
		var type = AssetHeader.Read( ref reader ).Type;
		if ( type != AssetType.Sound ) throw new InvalidDataException( $"Type {(int)type} is not a sound" );
		var codec = (SoundCodec)reader.Int32();
		reader.Skip( 28 );
		int sampleRate = reader.Int32();
		int bits = reader.Byte(), channels = reader.Byte();
		int samples = reader.Int32();
		reader.Skip( 4 ); // bitrate
		int packetSize = reader.UInt16();
		reader.Skip( 10 );
		int tableSize = reader.Int32() * 4;
		int dataSize = codec == SoundCodec.Pcm ? samples * channels * (bits / 8) : reader.Int32();

		int total = tableSize + dataSize, start = body.Length + rest.Length - total;
		if ( sampleRate <= 0 || channels is 0 or > 8 || tableSize < 0 || dataSize < 0 || start < 0 ) throw new InvalidDataException( "Bad sound header" );
		var audio = new byte[total];
		int fromBody = Math.Max( body.Length - start, 0 );
		body.AsSpan( body.Length - fromBody ).CopyTo( audio );
		rest.AsSpan( rest.Length - (total - fromBody) ).CopyTo( audio.AsSpan( fromBody ) );

		var packets = Array.Empty<ReadOnlyMemory<byte>>();
		var positions = Array.Empty<long>();
		if ( codec == SoundCodec.Vorbis ) (packets, positions) = ReadTable( audio, tableSize );
		else if ( codec == SoundCodec.Opus )
		{
			if ( packetSize == 0 ) throw new InvalidDataException( "Bad packet size" );
			// All packets have the same size.
			packets = Enumerable.Range( 0, dataSize / packetSize ).Select( i => (ReadOnlyMemory<byte>)audio.AsMemory( tableSize + i * packetSize, packetSize ) ).ToArray();
		}
		return new() { Codec = codec, SampleRate = sampleRate, BitsPerSample = bits, Channels = channels, Packets = packets, Positions = positions, Samples = codec == SoundCodec.Pcm ? audio : null };
	}

	/// <summary>The table ends with where each packet starts and which sample it ends on.</summary>
	static (ReadOnlyMemory<byte>[], long[]) ReadTable( byte[] audio, int tableSize )
	{
		int count = tableSize >= 8 ? BinaryPrimitives.ReadUInt16LittleEndian( audio ) : 0;
		int starts = tableSize - count * 8, ends = tableSize - count * 4;
		if ( count == 0 || starts < 6 ) throw new InvalidDataException( "Bad packet table" );
		int Start( int i ) => i == count ? audio.Length : tableSize + BinaryPrimitives.ReadInt32LittleEndian( audio.AsSpan( starts + i * 4 ) );

		var packets = new ReadOnlyMemory<byte>[count];
		var positions = new long[count];
		for ( int i = 0; i < count; i++ )
		{
			int from = Start( i ), to = Start( i + 1 );
			if ( from < tableSize || to < from || to > audio.Length ) throw new InvalidDataException( "Bad packet table" );
			packets[i] = audio.AsMemory( from, to - from );
			positions[i] = BinaryPrimitives.ReadUInt32LittleEndian( audio.AsSpan( ends + i * 4 ) );
		}
		return (packets, positions);
	}
}
