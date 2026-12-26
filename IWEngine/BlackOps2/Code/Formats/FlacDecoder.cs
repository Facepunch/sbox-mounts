using System;
using System.IO;
using System.Numerics;

namespace BlackOps2.Formats;

/// <summary>Sound as interleaved 16 bit samples.</summary>
public sealed record PcmSound( int Rate, int Channels, byte[] Data )
{
	public float Duration => Data.Length / 2f / Channels / Rate;
}

/// <summary>Decodes 16 bit FLAC, as RFC 9639 describes it.</summary>
public ref struct FlacDecoder
{
	readonly ReadOnlySpan<byte> _data;
	long _bit;

	FlacDecoder( ReadOnlySpan<byte> data ) => _data = data;

	public static PcmSound Decode( ReadOnlySpan<byte> data )
	{
		if ( !data.StartsWith( "fLaC"u8 ) ) throw new InvalidDataException( "Not a FLAC stream" );
		var decoder = new FlacDecoder( data ) { _bit = 32 };
		return decoder.ReadStream();
	}

	PcmSound ReadStream()
	{
		int rate = 0, channels = 0, bits = 0;
		long frames = 0;
		for ( bool last = false; !last; )
		{
			last = Read( 1 ) != 0;
			int type = (int)Read( 7 ), length = (int)Read( 24 );
			long end = _bit + length * 8L;
			if ( type == 0 )
			{
				_bit += 80;
				rate = (int)Read( 20 );
				channels = (int)Read( 3 ) + 1;
				bits = (int)Read( 5 ) + 1;
				frames = (long)Read( 4 ) << 32 | Read( 32 );
			}
			_bit = end;
		}
		if ( rate == 0 || bits != 16 || frames <= 0 || frames * channels * 2 > 1 << 30 ) throw new InvalidDataException( $"Unsupported FLAC: {rate} Hz, {bits} bits, {frames} frames" );

		var output = new byte[frames * channels * 2];
		var samples = new int[channels][];
		for ( int c = 0; c < channels; c++ ) samples[c] = new int[65536];
		for ( long done = 0; done < frames; )
		{
			int block = ReadFrame( samples, channels );
			int count = (int)Math.Min( block, frames - done );
			for ( int i = 0; i < count; i++ )
				for ( int c = 0; c < channels; c++ )
				{
					int sample = samples[c][i];
					if ( sample != (short)sample ) throw new InvalidDataException( "FLAC sample out of range" );
					long at = ((done + i) * channels + c) * 2;
					output[at] = (byte)sample;
					output[at + 1] = (byte)(sample >> 8);
				}
			done += block;
		}
		return new( rate, channels, output );
	}

	int ReadFrame( int[][] samples, int channels )
	{
		int start = (int)(_bit >> 3);
		if ( Read( 15 ) != 0x7FFC ) throw new InvalidDataException( "FLAC frame out of place" );
		Read( 1 );
		int sizeCode = (int)Read( 4 ), rateCode = (int)Read( 4 ), layout = (int)Read( 4 ), depth = (int)Read( 3 );
		Read( 1 );
		// The frame's number, as long as its leading ones say
		int leading = BitOperations.LeadingZeroCount( ~(Read( 8 ) << 24) );
		if ( leading > 1 ) _bit += (leading - 1) * 8;

		int size = sizeCode switch
		{
			1 => 192,
			>= 2 and <= 5 => 576 << (sizeCode - 2),
			6 => (int)Read( 8 ) + 1,
			7 => (int)Read( 16 ) + 1,
			>= 8 => 256 << (sizeCode - 8),
			_ => 0
		};
		_bit += rateCode switch { 12 => 8, 13 or 14 => 16, _ => 0 };
		_bit += 8;
		if ( size == 0 || depth is not (0 or 4) || (layout < 8 ? layout + 1 : layout <= 10 ? 2 : 0) != channels ) throw new InvalidDataException( "Bad FLAC frame" );

		// Stereo can be stored as one side and the difference, which needs a bit more
		for ( int c = 0; c < channels; c++ )
			ReadChannel( samples[c].AsSpan( 0, size ), (layout, c) is (8, 1 ) or (9, 0 ) or (10, 1 ) ? 17 : 16 );
		_bit = _bit + 7 & ~7L;
		if ( Checksum( _data[start..(int)(_bit >> 3)] ) != Read( 16 ) ) throw new InvalidDataException( "Damaged FLAC frame" );

		if ( layout < 8 ) return size;
		var (left, right) = (samples[0], samples[1]);
		for ( int i = 0; i < size; i++ )
		{
			if ( layout == 8 ) right[i] = left[i] - right[i];
			else if ( layout == 9 ) left[i] += right[i];
			else
			{
				int side = right[i], middle = left[i] << 1 | side & 1;
				left[i] = middle + side >> 1;
				right[i] = middle - side >> 1;
			}
		}
		return size;
	}

	static readonly ushort[] ChecksumTable = MakeChecksumTable();

	static ushort[] MakeChecksumTable()
	{
		var table = new ushort[256];
		for ( int i = 0; i < 256; i++ )
		{
			int value = i << 8;
			for ( int bit = 0; bit < 8; bit++ ) value = value << 1 ^ ((value & 0x8000) != 0 ? 0x8005 : 0);
			table[i] = (ushort)value;
		}
		return table;
	}

	static ushort Checksum( ReadOnlySpan<byte> data )
	{
		ushort sum = 0;
		foreach ( var value in data ) sum = (ushort)(sum << 8 ^ ChecksumTable[sum >> 8 ^ value]);
		return sum;
	}

	void ReadChannel( Span<int> samples, int bits )
	{
		Read( 1 );
		int type = (int)Read( 6 ), wasted = Read( 1 ) != 0 ? ReadZeros() + 1 : 0;
		bits -= wasted;

		if ( type == 0 ) samples.Fill( ReadSigned( bits ) );
		else if ( type == 1 )
			for ( int i = 0; i < samples.Length; i++ ) samples[i] = ReadSigned( bits );
		else if ( type is >= 8 and <= 12 )
		{
			int order = type - 8;
			for ( int i = 0; i < order; i++ ) samples[i] = ReadSigned( bits );
			ReadResidual( samples, order );
			Predict( samples, order switch { 1 => [1], 2 => [2, -1], 3 => [3, -3, 1], 4 => [4, -6, 4, -1], _ => [] }, 0 );
		}
		else if ( type >= 32 )
		{
			int order = type - 31;
			for ( int i = 0; i < order; i++ ) samples[i] = ReadSigned( bits );
			int precision = (int)Read( 4 ) + 1, shift = ReadSigned( 5 );
			if ( precision == 16 || shift < 0 ) throw new InvalidDataException( "Bad FLAC predictor" );
			Span<int> weights = stackalloc int[order];
			for ( int i = 0; i < order; i++ ) weights[i] = ReadSigned( precision );
			ReadResidual( samples, order );
			Predict( samples, weights, shift );
		}
		else throw new InvalidDataException( "Unknown FLAC channel type" );

		if ( wasted > 0 )
			for ( int i = 0; i < samples.Length; i++ ) samples[i] <<= wasted;
	}

	/// <summary>Samples are stored as how far off a guess from the ones before is.</summary>
	static void Predict( Span<int> samples, ReadOnlySpan<int> weights, int shift )
	{
		for ( int i = weights.Length; i < samples.Length; i++ )
		{
			long guess = 0;
			for ( int w = 0; w < weights.Length; w++ ) guess += (long)weights[w] * samples[i - 1 - w];
			samples[i] += (int)(guess >> shift);
		}
	}

	void ReadResidual( Span<int> samples, int order )
	{
		int method = (int)Read( 2 ), parts = 1 << (int)Read( 4 ), width = method == 0 ? 4 : 5;
		if ( method > 1 || samples.Length % parts != 0 ) throw new InvalidDataException( "Bad FLAC residual" );
		int i = order;
		for ( int part = 1; part <= parts; part++ )
		{
			int end = samples.Length / parts * part;
			int rice = (int)Read( width );
			if ( rice == (1 << width) - 1 )
			{
				int raw = (int)Read( 5 );
				for ( ; i < end; i++ ) samples[i] = ReadSigned( raw );
			}
			else
				for ( ; i < end; i++ )
				{
					uint value = (uint)ReadZeros() << rice | Read( rice );
					samples[i] = (int)(value >> 1) ^ -(int)(value & 1);
				}
		}
	}

	/// <summary>The next 64 bits; at least 57 of them are real.</summary>
	readonly ulong Peek()
	{
		int at = (int)(_bit >> 3);
		ulong bits = 0;
		if ( at + 8 <= _data.Length ) bits = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian( _data[at..] );
		else
			for ( int i = 0; i < 8; i++ ) bits = bits << 8 | (at + i < _data.Length ? _data[at + i] : 0u);
		return bits << (int)(_bit & 7);
	}

	uint Read( int count )
	{
		if ( count == 0 ) return 0;
		if ( _bit + count > _data.Length * 8L ) throw new InvalidDataException( "FLAC stream ends early" );
		uint value = (uint)(Peek() >> 64 - count);
		_bit += count;
		return value;
	}

	int ReadSigned( int count ) => count == 0 ? 0 : (int)(Read( count ) << 32 - count) >> 32 - count;

	int ReadZeros()
	{
		for ( int zeros = 0; ; )
		{
			if ( _bit >= _data.Length * 8L ) throw new InvalidDataException( "FLAC stream ends early" );
			ulong next = Peek();
			int more = BitOperations.LeadingZeroCount( next );
			if ( more < 57 )
			{
				_bit += more + 1;
				return zeros + more;
			}
			zeros += 56;
			_bit += 56;
		}
	}
}
