using System.Buffers.Binary;

namespace Unity;

/// <summary>AudioClips reference a single-sample FSB5 bank of 16-bit PCM or Vorbis.</summary>
internal static class AudioData
{
	// Unity's compression formats, and FMOD's for the sample in the bank.
	const int Pcm = 0, Vorbis = 1;
	const int Pcm16 = 2, FmodVorbis = 15;

	// Kinds of chunk after a sample's header.
	const int LoopChunk = 3, VorbisChunk = 11;

	static int Int32( ReadOnlySpan<byte> data ) => BinaryPrimitives.ReadInt32LittleEndian( data );

	/// <summary>Whether the clip, read from just after its name, plays. A Vorbis sample also needs a setup header we have.</summary>
	public static bool IsPlayable( UnityData game, ObjectReader header )
	{
		header.Skip( 32 ); // settings
		var source = header.String();
		long offset = header.Int64(), size = header.Int64();
		int format = header.Int32();
		if ( format == Pcm ) return true;
		if ( format != Vorbis ) return false;
		Span<byte> start;
		try { start = game.Read( source, offset, (int)Math.Min( size, 512 ) ); }
		catch ( Exception e ) when ( e is IOException or InvalidDataException ) { return false; }
		return start.Length >= 68 && Int32( start[24..] ) == FmodVorbis
			&& Chunk( start[60..], VorbisChunk ) is { Length: >= 4 } chunk && VorbisSetups.Find( (uint)Int32( chunk ) ) is not null;
	}

	public static bool IsVorbis( ObjectRef asset )
	{
		var reader = asset.Open();
		reader.SkipBytes();
		reader.Skip( 32 ); // settings
		reader.SkipBytes(); // source
		reader.Skip( 16 ); // offset, size
		return reader.Int32() == Vorbis;
	}

	public static Span<byte> ReadPcm( UnityData game, ObjectRef asset, out SoundFile.PcmOptions options )
	{
		var reader = asset.Open();
		reader.SkipBytes();
		reader.Skip( 4 ); // load type
		options = new() { Channels = reader.Int32(), Rate = reader.UInt32(), Bits = reader.Int32() };
		reader.Skip( 16 ); // length, load flags, subsound, flags
		var source = reader.String();
		var bank = game.Read( source, reader.Int64(), checked((int)reader.Int64()) ).AsSpan();
		ulong header = Sample( bank, Pcm16, source, out var sample, out var data );
		if ( Chunk( sample, LoopChunk ) is { Length: >= 8 } loop )
		{
			options.LoopStart = Int32( loop );
			options.LoopEnd = Int32( loop[4..] );
		}

		if ( options.Bits != 16 || options.Rate == 0 || options.Channels is not (1 or 2) )
			throw new InvalidDataException( $"Invalid PCM format in {source}." );
		int offset = checked((int)(header >> 7 & 0x7FFFFFF) * 32);
		int bytes = checked((int)(header >> 34) * options.Channels * sizeof( short ));
		return data.Slice( offset, bytes );
	}

	/// <summary>Rebuilds the sample as an Ogg Vorbis stream, with the setup header FMOD left out.</summary>
	public static byte[] ReadVorbis( UnityData game, ObjectRef asset, out SoundFile.LoadOptions options )
	{
		var reader = asset.Open();
		var name = reader.String();
		reader.Skip( 4 ); // load type
		int channels = reader.Int32(), rate = reader.Int32();
		reader.Skip( 4 + 16 ); // bits, length, load flags, subsound, flags
		var source = reader.String();
		var bank = game.Read( source, reader.Int64(), checked((int)reader.Int64()) ).AsSpan();
		ulong header = Sample( bank, FmodVorbis, source, out var sample, out var data );

		options = new();
		if ( Chunk( sample, LoopChunk ) is { Length: >= 8 } loop )
		{
			options.LoopStart = Int32( loop );
			options.LoopEnd = Int32( loop[4..] );
		}

		if ( Chunk( sample, VorbisChunk ) is not { Length: >= 4 } chunk || VorbisSetups.Find( (uint)Int32( chunk ) ) is not { } setup )
			throw new NotSupportedException( $"Sound {name} uses a Vorbis setup header we don't have." );
		if ( rate <= 0 || channels is < 1 or > 8 )
			throw new InvalidDataException( $"Invalid Vorbis format in {source}." );
		data = data[checked((int)(header >> 7 & 0x7FFFFFF) * 32)..];
		return OggVorbis.Write( data, channels, rate, (long)(header >> 34), setup );
	}

	/// <summary>Returns the packed header of the bank's only sample, the chunks after it and the bank's sample data.</summary>
	static ulong Sample( Span<byte> bank, int format, string source, out Span<byte> sample, out Span<byte> data )
	{
		if ( bank.Length < 68 || !bank.StartsWith( "FSB5"u8 ) || Int32( bank[4..] ) != 1 || Int32( bank[8..] ) != 1 || Int32( bank[24..] ) != format )
			throw new InvalidDataException( $"Expected a single {(format == Pcm16 ? "PCM16" : "Vorbis")} sample in {source}." );
		sample = bank.Slice( 60, Int32( bank[12..] ) );
		data = bank.Slice( checked(60 + sample.Length + Int32( bank[16..] )), Int32( bank[20..] ) );
		return BinaryPrimitives.ReadUInt64LittleEndian( sample );
	}

	/// <summary>The contents of the first chunk of a type after a sample's header, or empty. Cut short if the data is.</summary>
	static Span<byte> Chunk( Span<byte> sample, int type )
	{
		if ( sample.Length < 8 ) return default;
		ulong header = BinaryPrimitives.ReadUInt64LittleEndian( sample );
		sample = sample[8..];
		for ( bool more = (header & 1) != 0; more && sample.Length >= 4; )
		{
			uint chunk = (uint)Int32( sample );
			more = (chunk & 1) != 0;
			int length = (int)(chunk >> 1 & 0xFFFFFF);
			if ( chunk >> 25 == type ) return sample.Slice( 4, Math.Min( length, sample.Length - 4 ) );
			if ( length > sample.Length - 4 ) break;
			sample = sample[(4 + length)..];
		}
		return default;
	}
}
