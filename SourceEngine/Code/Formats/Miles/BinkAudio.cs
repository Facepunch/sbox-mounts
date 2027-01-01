using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;

namespace Source1;

/// <summary>
/// RAD's Bink Audio as Miles 10 stores it: the "1FCB" streams in Titanfall 2's .mstr files, decoded the way the game's
/// binkawin64.dll decodes them. A stream is a 24-byte header and a seek table, then blocks, each a 0x9999 marker, its size
/// and one transform block per channel pair. Each channel's block is two floats, a quantiser per critical band and runs of
/// fixed-width coefficients; an inverse DCT turns them into 2048, 1024 or 512 samples (by sample rate) and the first
/// sixteenth of each block is crossfaded into the end of the last.
/// </summary>
internal static class BinkAudio
{
	/// <summary>Interleaved 16-bit samples.</summary>
	public readonly record struct Pcm( short[] Samples, int Channels, int SampleRate )
	{
		public int Frames => Channels == 0 ? 0 : Samples.Length / Channels;
	}

	const uint Magic = 0x42434631;
	const ushort BlockMarker = 0x9999;

	/// <summary>Critical band edges in Hz; the bands below half the sample rate are used.</summary>
	static readonly int[] BandEdgesHz = [0, 100, 200, 300, 400, 510, 630, 770, 920, 1080, 1270, 1480, 1720, 2000, 2320, 2700, 3150, 3700, 4400, 5300, 6400, 7700, 9500, 12000, 15500];

	/// <summary>How many groups of 8 coefficients a long run covers, by its 4-bit code.</summary>
	static readonly byte[] LongRunGroups = [2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 32, 64];

	/// <summary>The step size for each 8-bit band quantiser (indices above 95 use the last).</summary>
	static readonly float[] QuantiserSteps =
	[
		1f, 1.1651987f, 1.3576881f, 1.5819764f, 1.8433169f, 2.1478305f, 2.5026493f, 2.9160838f,
		3.3978171f, 3.9591322f, 4.613176f, 5.3752666f, 6.2632537f, 7.297935f, 8.503545f, 9.908319f,
		11.545161f, 13.452407f, 15.674727f, 18.264172f, 21.281391f, 24.797049f, 28.89349f, 33.666656f,
		39.228348f, 45.70882f, 53.259857f, 62.05832f, 72.31027f, 84.25584f, 98.1748f, 114.39314f,
		133.29074f, 155.31021f, 180.96725f, 210.86281f, 245.69708f, 286.28592f, 333.58f, 388.68698f,
		452.89758f, 527.7157f, 614.8936f, 716.47327f, 834.83374f, 972.74725f, 1133.4438f, 1320.6873f,
		1538.8632f, 1793.0814f, 2089.2961f, 2434.445f, 2836.6123f, 3305.2173f, 3851.2349f, 4487.454f,
		5228.7754f, 6092.5625f, 7099.0464f, 8271.8f, 9638.29f, 11230.523f, 13085.792f, 15247.548f,
		17766.424f, 20701.414f, 24121.26f, 28106.062f, 32749.148f, 38159.266f, 44463.125f, 51808.38f,
		60367.055f, 70339.62f, 81959.63f, 95499.26f, 111275.62f, 129658.2f, 151077.58f, 176035.39f,
		205116.22f, 239001.16f, 278483.84f, 324489.03f, 378094.2f, 440554.88f, 513333.97f, 598136.06f,
		696947.4f, 812082.2f, 946237.2f, 1102554.4f, 1284694.9f, 1496924.9f, 1744214.9f, 2032357f,
	];

	const long YieldIntervalMs = 50;

	static (int Channels, int Rate, int Frames, int StartPosition) ReadHeader( ReadOnlySpan<byte> data )
	{
		if ( data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian( data ) != Magic || data[4] > 2 )
			throw new InvalidDataException( "Not a Bink Audio stream." );
		int channels = data[5], rate = BinaryPrimitives.ReadUInt16LittleEndian( data[6..] );
		var frames = (int)BinaryPrimitives.ReadUInt32LittleEndian( data[8..] );
		var seekEntries = BinaryPrimitives.ReadUInt32LittleEndian( data[20..] );
		if ( data[4] == 2 )
			seekEntries &= 0xffff;
		if ( channels == 0 || rate == 0 )
			throw new InvalidDataException( "Bink Audio stream has no channels." );
		return (channels, rate, frames, 24 + (int)seekEntries * 2);
	}

	static bool DecodeBlock( ReadOnlySpan<byte> data, ref int position, Decoder decoder, int pairs, int channels, int frames, int advance, int at, short[][] previous, short[] output )
	{
		if ( BinaryPrimitives.ReadUInt16LittleEndian( data[position..] ) != BlockMarker )
			return false;
		var size = BinaryPrimitives.ReadUInt16LittleEndian( data[(position + 2)..] );
		var block = data.Slice( position + 4, Math.Min( size, data.Length - position - 4 ) );
		position += 4 + size;

		var word = 0;
		for ( var pair = 0; pair < pairs; pair++ )
		{
			var count = Math.Min( 2, channels - pair * 2 );
			var samples = decoder.DecodePair( block, ref word, count );
			var overlap = samples.Length / 16;
			if ( previous[pair] is { } tail )
				Crossfade( samples, tail );
			previous[pair] = samples[^overlap..];

			var keep = Math.Min( advance, frames - at );
			for ( var i = 0; i < keep * count; i++ )
				output[(at + i / count) * channels + pair * 2 + i % count] = samples[i];
		}
		return true;
	}

	public static Pcm Decode( ReadOnlySpan<byte> data )
	{
		var (channels, rate, frames, position) = ReadHeader( data );
		var decoder = new Decoder( rate );
		var pairs = (channels + 1) / 2;
		var previous = new short[pairs][];
		var output = new short[frames * channels];
		var advance = decoder.Size - decoder.Size / 16;

		for ( var at = 0; at < frames && position + 4 <= data.Length; at += advance )
		{
			if ( !DecodeBlock( data, ref position, decoder, pairs, channels, frames, advance, at, previous, output ) )
				break;
		}
		return new Pcm( output, channels, rate );
	}

	/// <summary>
	/// Decodes a Bink Audio stream cooperatively, yielding periodically on the current worker synchronization context
	/// so long ambient or soundscape streams do not trigger the engine's non-yielding task watchdog.
	/// </summary>
	public static async Task<Pcm> DecodeAsync( byte[] data )
	{
		var (channels, rate, frames, position) = ReadHeader( data );
		var decoder = new Decoder( rate );
		var pairs = (channels + 1) / 2;
		var previous = new short[pairs][];
		var output = new short[frames * channels];
		var advance = decoder.Size - decoder.Size / 16;
		var slice = Stopwatch.StartNew();
		var blocks = 0;

		for ( var at = 0; at < frames && position + 4 <= data.Length; at += advance )
		{
			if ( !DecodeBlock( data, ref position, decoder, pairs, channels, frames, advance, at, previous, output ) )
				break;
			if ( (++blocks & 7) == 0 && slice.ElapsedMilliseconds >= YieldIntervalMs )
			{
				await Task.Yield();
				slice.Restart();
			}
		}
		return new Pcm( output, channels, rate );
	}

	/// <summary>Blends the start of a block from the previous block's tail to its own samples, in integer steps.</summary>
	static void Crossfade( short[] samples, short[] tail )
	{
		var length = tail.Length;
		var shift = BitOperations.Log2( (uint)length );
		for ( var i = 0; i < length; i++ )
			samples[i] = (short)Math.Clamp( (samples[i] * i + tail[i] * (length - i)) >> shift, short.MinValue, short.MaxValue );
	}

	/// <summary>The per-stream decoding state: transform size, band layout and buffers.</summary>
	sealed class Decoder
	{
		public readonly int Size;
		readonly float _scale;
		readonly int[] _bandEnds;
		readonly float[] _steps;
		readonly float[] _coefficients;
		readonly float[][] _channels;
		readonly InverseDct _transform;

		public Decoder( int rate )
		{
			Size = rate >= 44100 ? 2048 : rate >= 22050 ? 1024 : 512;
			// sqrt(2 / Size), as the DLL's constants for each size.
			_scale = Size switch { 2048 => 0.03125f, 1024 => 0.044194173f, _ => 0.0625f };

			// Band ends in coefficient pairs: each edge's share of the Nyquist frequency, at least 1, then the end.
			var nyquist = (rate + 1) >> 1;
			var bands = 0;
			while ( bands < BandEdgesHz.Length && BandEdgesHz[bands] < nyquist )
				bands++;
			_bandEnds = new int[bands + 1];
			for ( var i = 0; i < bands; i++ )
				_bandEnds[i] = Math.Max( 1, BandEdgesHz[i] * (Size / 2) / nyquist );
			_bandEnds[bands] = Size / 2;

			_steps = new float[bands + 1];
			_coefficients = new float[Size];
			_channels = [new float[Size], new float[Size]];
			_transform = new InverseDct( Size );
		}

		/// <summary>
		/// Decodes one or two channels from the block, starting at a 32-bit word: two skipped bits, then each channel's
		/// coefficients. Returns interleaved samples and moves <paramref name="word"/> past the words read.
		/// </summary>
		public short[] DecodePair( ReadOnlySpan<byte> block, ref int word, int count )
		{
			var bits = new BitReader( block, word );
			bits.Read( 2 );
			for ( var c = 0; c < count; c++ )
			{
				ReadCoefficients( ref bits );
				_transform.Run( _coefficients, _channels[c] );
			}
			word = bits.Word;

			var samples = new short[Size * count];
			for ( var i = 0; i < Size; i++ )
				for ( var c = 0; c < count; c++ )
					samples[i * count + c] = (short)Math.Clamp( _channels[c][i] * _scale, short.MinValue, short.MaxValue );
			return samples;
		}

		void ReadCoefficients( ref BitReader bits )
		{
			Array.Clear( _coefficients );
			_coefficients[0] = bits.ReadFloat();
			_coefficients[1] = bits.ReadFloat();
			_steps[0] = 0;
			for ( var b = 1; b < _steps.Length; b++ )
				_steps[b] = QuantiserSteps[Math.Min( (int)bits.Read( 8 ), QuantiserSteps.Length - 1 )];

			// Runs of 8 coefficients (or a long run of several groups) share a bit width; a width of 0 leaves them zero.
			var band = 0;
			var i = 2;
			while ( i < Size )
			{
				var groups = bits.Read( 1 ) == 1 ? LongRunGroups[bits.Read( 4 )] : 1;
				var end = Math.Min( Size, i + groups * 8 );
				var width = (int)bits.Read( 4 );
				if ( width == 0 )
				{
					i = end;
					continue;
				}
				while ( i < end )
				{
					while ( _bandEnds[band] * 2 <= i )
						band++;
					var step = _steps[band];
					for ( var stop = Math.Min( _bandEnds[band] * 2, end ); i < stop; i++ )
					{
						var magnitude = bits.Read( width );
						if ( magnitude != 0 )
							_coefficients[i] = bits.Read( 1 ) == 1 ? -step * magnitude : step * magnitude;
					}
				}
			}
		}
	}

	/// <summary>Reads bits lowest first, loading the data a 32-bit little-endian word at a time.</summary>
	ref struct BitReader
	{
		readonly ReadOnlySpan<byte> _data;
		ulong _pending;
		int _available;

		public BitReader( ReadOnlySpan<byte> data, int word )
		{
			_data = data;
			Word = word;
		}

		/// <summary>The next word not yet loaded.</summary>
		public int Word { get; private set; }

		public uint Read( int count )
		{
			if ( _available < count )
			{
				uint next = 0;
				for ( int i = 0, offset = Word * 4; i < 4 && offset + i < _data.Length; i++ )
					next |= (uint)_data[offset + i] << (i * 8);
				_pending |= (ulong)next << _available;
				_available += 32;
				Word++;
			}
			var value = (uint)(_pending & ((1UL << count) - 1));
			_pending >>= count;
			_available -= count;
			return value;
		}

		/// <summary>
		/// A 29-bit float: a 5-bit power of two, a 23-bit mantissa and a sign. The DLL scales by 2^(power - 23) from a table
		/// whose entries past 23 are effectively zero.
		/// </summary>
		public float ReadFloat()
		{
			var value = Read( 29 );
			var power = (int)(value & 31);
			var magnitude = power > 23 ? 0 : MathF.ScaleB( (value >> 5) & 0x7fffff, power - 23 );
			return (value & (1u << 28)) != 0 ? -magnitude : magnitude;
		}
	}

	/// <summary>
	/// y[m] = X[0]/2 + sum X[k] cos(pi k (2m + 1) / 2N), as the real part of a 2N-point inverse FFT of X[k] e^(i pi k / 2N).
	/// </summary>
	sealed class InverseDct
	{
		readonly int _n;
		readonly float[] _twiddleRe, _twiddleIm, _rootRe, _rootIm;
		readonly float[] _re, _im;
		readonly int[] _reverse;

		public InverseDct( int n )
		{
			_n = n;
			var size = n * 2;
			_twiddleRe = new float[n];
			_twiddleIm = new float[n];
			for ( var k = 0; k < n; k++ )
			{
				_twiddleRe[k] = (float)Math.Cos( Math.PI * k / size );
				_twiddleIm[k] = (float)Math.Sin( Math.PI * k / size );
			}
			_rootRe = new float[size / 2];
			_rootIm = new float[size / 2];
			for ( var k = 0; k < size / 2; k++ )
			{
				_rootRe[k] = (float)Math.Cos( 2 * Math.PI * k / size );
				_rootIm[k] = (float)Math.Sin( 2 * Math.PI * k / size );
			}
			_re = new float[size];
			_im = new float[size];
			_reverse = new int[size];
			var bits = BitOperations.Log2( (uint)size );
			for ( var i = 0; i < size; i++ )
				_reverse[i] = (int)(ReverseBits( (uint)i ) >> (32 - bits));
		}

		static uint ReverseBits( uint v )
		{
			v = ((v >> 1) & 0x55555555) | ((v & 0x55555555) << 1);
			v = ((v >> 2) & 0x33333333) | ((v & 0x33333333) << 2);
			v = ((v >> 4) & 0x0F0F0F0F) | ((v & 0x0F0F0F0F) << 4);
			v = ((v >> 8) & 0x00FF00FF) | ((v & 0x00FF00FF) << 8);
			return (v >> 16) | (v << 16);
		}

		public void Run( float[] input, float[] output )
		{
			var size = _n * 2;
			Array.Clear( _re );
			Array.Clear( _im );
			for ( var k = 0; k < _n; k++ )
			{
				var x = k == 0 ? input[0] * 0.5f : input[k];
				var j = _reverse[k];
				_re[j] = x * _twiddleRe[k];
				_im[j] = x * _twiddleIm[k];
			}
			// Iterative radix-2 with e^(+i...): the unnormalised inverse transform.
			for ( var length = 2; length <= size; length <<= 1 )
			{
				var halfLength = length >> 1;
				var stride = size / length;
				for ( var start = 0; start < size; start += length )
				{
					for ( var k = 0; k < halfLength; k++ )
					{
						float wr = _rootRe[k * stride], wi = _rootIm[k * stride];
						int a = start + k, b = a + halfLength;
						var tr = _re[b] * wr - _im[b] * wi;
						var ti = _re[b] * wi + _im[b] * wr;
						_re[b] = _re[a] - tr;
						_im[b] = _im[a] - ti;
						_re[a] += tr;
						_im[a] += ti;
					}
				}
			}
			Array.Copy( _re, output, _n );
		}
	}
}
