// A C# port of the parts of vgmstream's clHCA decoder that the game's sound banks need, ISC licensed; see LICENSE.txt
// in this folder.

using System;
using System.Buffers.Binary;

namespace HedgehogEngine;

/// <summary>
/// CRI HCA as the remaster's sound banks hold it. A big-endian header of chunks ("HCA", "fmt", "comp", an optional
/// "loop", "ciph", "pad") is followed by fixed-size frames of 1024 samples a channel: { u16 0xFFFF, 9-bit noise level,
/// 7-bit evaluation boundary }, each channel's scale factors, then eight subframes of 128 quantised MDCT coefficients
/// a channel, and a CRC16. Only what those banks use is decoded: unencrypted streams of independent channels, with
/// no joint-stereo or high-frequency band groups.
/// </summary>
static class Hca
{
	/// <summary>The stream's samples, interleaved, and the sample range it loops over (-1 when it doesn't loop).</summary>
	public static (short[] Samples, int Channels, int Rate, int LoopStart, int LoopEnd) Decode( byte[] data )
	{
		static uint Tag( byte[] d, int at ) => at + 4 <= d.Length ? BinaryPrimitives.ReadUInt32BigEndian( d.AsSpan( at ) ) & 0x7F7F7F7F : 0;
		static int U16( byte[] d, int at ) => BinaryPrimitives.ReadUInt16BigEndian( d.AsSpan( at ) );
		static int I32( byte[] d, int at ) => BinaryPrimitives.ReadInt32BigEndian( d.AsSpan( at ) );

		// "HCA\0" { u16 version, u16 header size }, "fmt\0" { u8 channels, u24 rate, u32 frames, u16 encoder delay,
		// u16 padding }, "comp" { u16 frame size, u8 lowest resolution, u8 highest, u8 tracks, u8 channel layout,
		// u8 bands, u8 coded bands, u8 joint-stereo bands, u8 bands per high-frequency group, u8 mid/side, u8 }.
		if ( data.Length < 48 || Tag( data, 0 ) != 0x48434100 || Tag( data, 8 ) != 0x666D7400 )
			throw new InvalidDataException( "Not an HCA stream." );
		int version = U16( data, 4 ), headerSize = U16( data, 6 ), channels = data[12], rate = I32( data, 12 ) & 0xFFFFFF;
		int frames = I32( data, 16 ), delay = U16( data, 20 ), padding = U16( data, 22 );
		int frameSize = U16( data, 28 ), lowest = data[30], highest = data[31], bands = data[35];

		// "loop" { u32 first frame, u32 last frame, u16 samples into the first, u16 samples left off the last }.
		int next = 40, loopStart = -1, loopEnd = -1;
		if ( Tag( data, next ) == 0x6C6F6F70 )
		{
			loopStart = I32( data, 44 ) * 1024 - delay + U16( data, 52 );
			loopEnd = (I32( data, 48 ) + 1) * 1024 - delay - U16( data, 54 );
			next = 56;
		}
		if ( Tag( data, next ) == 0x63697068 && U16( data, next + 4 ) != 0 )
			throw new NotSupportedException( "Encrypted HCA isn't supported." );
		if ( version < 0x200 || Tag( data, 24 ) != 0x636F6D70 || data[33] >= 0x80 || data[36] != 0 || data[37] != 0 || data[38] != 0 )
			throw new NotSupportedException( $"HCA {version >> 8}.{version & 255} with band groups or an older header isn't supported." );
		if ( channels == 0 || bands is 0 or > 128 || frameSize < 8 || highest > 15 || lowest > highest || frames <= 0
			|| headerSize + (long)frames * frameSize > data.Length )
			throw new InvalidDataException( "Bad or cut short HCA stream." );

		int total = Math.Max( frames * 1024 - delay - padding, 0 );
		var samples = new short[total * channels];
		var state = new Channel[channels];
		for ( int c = 0; c < channels; c++ ) state[c] = new Channel();
		var wave = new float[128];
		uint random = 1;
		for ( int frame = 0; frame < frames; frame++ )
		{
			var bits = new Bits( data, headerSize + frame * frameSize, frameSize );
			if ( bits.Take( 16 ) != 0xFFFF ) throw new InvalidDataException( "HCA frame out of sync." );
			uint noise = (uint)(bits.Take( 9 ) << 8) - (uint)bits.Take( 7 );
			foreach ( var channel in state ) channel.ReadScales( ref bits, bands, noise, lowest, highest );
			for ( int sub = 0; sub < 8; sub++ )
			{
				for ( int c = 0; c < channels; c++ )
				{
					state[c].ReadSpectrum( ref bits, bands );
					if ( lowest == 0 ) state[c].FillNoise( ref random );
					state[c].Transform( wave );
					for ( int i = 0, at = frame * 1024 + sub * 128 - delay; i < 128; i++, at++ )
						if ( at >= 0 && at < total )
							samples[at * channels + c] = (short)Math.Clamp( (int)(wave[i] * 32768), short.MinValue, short.MaxValue );
				}
			}
		}
		return (samples, channels, rate, Math.Min( loopStart, total ), Math.Min( loopEnd, total ));
	}

	/// <summary>A frame's bits, most significant first. Bits past the frame's end read as 0.</summary>
	struct Bits( byte[] data, int start, int size )
	{
		int bit;

		public readonly int Peek( int count )
		{
			int value = 0;
			for ( int i = bit; i < bit + count; i++ )
				value = value << 1 | ((i >> 3) < size ? data[start + (i >> 3)] >> (7 - (i & 7)) & 1 : 0);
			return value;
		}

		public void Skip( int count ) => bit += count;

		public int Take( int count )
		{
			int value = Peek( count );
			bit += count;
			return value;
		}
	}

	sealed class Channel
	{
		readonly int[] scale = new int[128], resolution = new int[128];
		// Bands left uncoded (resolution 0) from the front, coded ones from the back.
		readonly int[] order = new int[128];
		readonly float[] gain = new float[128], previous = new float[128];
		float[] spectrum = new float[128], work = new float[128];
		int uncoded, coded;

		public void ReadScales( ref Bits bits, int bands, uint noise, int lowest, int highest )
		{
			// A 3-bit width, then every scale factor as 6 bits (width 6 and up), or the first as 6 bits and the rest as
			// differences of that width from the one before, where the all-ones difference means a whole 6-bit value.
			int width = bits.Take( 3 );
			if ( width >= 6 )
			{
				for ( int i = 0; i < bands; i++ ) scale[i] = bits.Take( 6 );
			}
			else if ( width > 0 )
			{
				int whole = (1 << width) - 1, value = scale[0] = bits.Take( 6 );
				for ( int i = 1; i < bands; i++ )
				{
					int difference = bits.Take( width );
					scale[i] = value = difference == whole ? bits.Take( 6 ) : (value - (whole >> 1) + difference) & 63;
				}
			}
			else
			{
				Array.Clear( scale );
			}

			// How finely each band is quantised follows from its scale factor and the frame's noise level.
			uncoded = coded = 0;
			for ( int i = 0; i < bands; i++ )
			{
				int value = 0;
				if ( scale[i] > 0 )
				{
					int position = (int)((noise + (uint)i) >> 8) + 1 - (5 * scale[i] >> 1);
					value = Math.Clamp( position < 0 ? 15 : position <= 65 ? Resolutions[position] : 0, lowest, highest );
					if ( value == 0 ) order[uncoded++] = i;
					else order[127 - coded++] = i;
				}
				resolution[i] = value;
				gain[i] = ScaleGains[scale[i]] * ResolutionGains[value];
			}
		}

		public void ReadSpectrum( ref Bits bits, int bands )
		{
			for ( int i = 0; i < bands; i++ )
			{
				int width = Widths[resolution[i]], code = bits.Peek( width ), value;
				if ( resolution[i] > 7 )
				{
					// Magnitude with the sign in the lowest bit; zero has no sign bit.
					value = (code & 1) == 0 ? code >> 1 : -(code >> 1);
					bits.Skip( value == 0 ? width - 1 : width );
				}
				else
				{
					value = CodeValues[resolution[i] * 16 + code];
					bits.Skip( CodeWidths[resolution[i] * 16 + code] );
				}
				spectrum[i] = gain[i] * value;
			}
			Array.Clear( spectrum, bands, 128 - bands );
		}

		/// <summary>Fills each uncoded band with a random coded band's value, scaled by the two bands' scale factors.</summary>
		public void FillNoise( ref uint random )
		{
			if ( coded == 0 ) return;
			for ( int i = 0; i < uncoded; i++ )
			{
				random = 0x343FD * random + 0x269EC3;
				int target = order[i], source = order[128 - coded + ((int)(random >> 16 & 0x7FFF) * coded >> 15)];
				spectrum[target] = NoiseGains[Math.Max( scale[target] - scale[source] + 62, 0 )] * spectrum[source];
			}
		}

		/// <summary>
		/// The inverse MDCT of the subframe's spectrum, as a DCT-IV of seven sum and difference passes and seven
		/// rotation passes, windowed and overlapped with the subframe before.
		/// </summary>
		public void Transform( float[] wave )
		{
			float[] from = spectrum, to = work;
			for ( int stage = 0, size = 64; stage < 7; stage++, size >>= 1 )
			{
				for ( int block = 0, s = 0, sum = 0, difference = size; block < 64 / size; block++, sum += size, difference += size )
				{
					for ( int k = 0; k < size; k++ )
					{
						float a = from[s++], b = from[s++];
						to[sum++] = a + b;
						to[difference++] = a - b;
					}
				}
				(from, to) = (to, from);
			}
			for ( int stage = 0, size = 1; stage < 7; stage++, size <<= 1 )
			{
				float[] cosine = Cosines[stage], sine = Sines[stage];
				for ( int block = 0, t = 0, s = 0, up = 0, down = size * 2 - 1; block < 64 / size; block++, s += size, up += size, down += size * 3 )
				{
					for ( int k = 0; k < size; k++, t++ )
					{
						float a = from[s], b = from[s++ + size];
						to[up++] = a * cosine[t] - b * sine[t];
						to[down--] = a * sine[t] + b * cosine[t];
					}
				}
				(from, to) = (to, from);
			}
			for ( int i = 0; i < 64; i++ )
			{
				wave[i] = Window[i] * from[i + 64] + previous[i];
				wave[i + 64] = Window[i + 64] * from[127 - i] - previous[i + 64];
				previous[i] = Window[127 - i] * from[63 - i];
				previous[i + 64] = Window[63 - i] * from[i];
			}
		}
	}

	// A band's resolution by where its scale factor sits against the noise level.
	static readonly byte[] Resolutions =
	[
		14, 14, 14, 14, 14, 14, 13, 13, 13, 13, 13, 13, 12, 12, 12, 12, 12, 12, 11, 11, 11, 11, 11, 11, 10, 10, 10, 10, 10, 10, 10, 9,
		9, 9, 9, 9, 9, 8, 8, 8, 8, 8, 8, 7, 6, 6, 5, 4, 4, 4, 3, 3, 3, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1,
	];

	// The most bits a coefficient takes at each resolution. Resolutions up to 7 use the prefix codes below, 16 a
	// resolution: the bits each code really takes, and its value.
	static readonly byte[] Widths = [0, 2, 3, 3, 4, 4, 4, 4, 5, 6, 7, 8, 9, 10, 11, 12];

	static readonly byte[] CodeWidths =
	[
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
		1, 1, 2, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
		2, 2, 2, 2, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0,
		2, 2, 3, 3, 3, 3, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0,
		3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 4, 4,
		3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 4, 4, 4, 4, 4, 4,
		3, 3, 3, 3, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4,
		3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4,
	];

	static readonly sbyte[] CodeValues =
	[
		0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 1, 1, -1, -1, 2, -2, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 1, -1, 2, -2, 3, -3, 0, 0, 0, 0, 0, 0, 0, 0,
		0, 0, 1, 1, -1, -1, 2, 2, -2, -2, 3, 3, -3, -3, 4, -4,
		0, 0, 1, 1, -1, -1, 2, 2, -2, -2, 3, -3, 4, -4, 5, -5,
		0, 0, 1, 1, -1, -1, 2, -2, 3, -3, 4, -4, 5, -5, 6, -6,
		0, 0, 1, -1, 2, -2, 3, -3, 4, -4, 5, -5, 6, -6, 7, -7,
	];

	static readonly float[] ScaleGains = new float[64], ResolutionGains = new float[16], NoiseGains = new float[126];
	static readonly float[][] Cosines = new float[7][], Sines = new float[7][];

	static Hca()
	{
		// One scale factor step is 2^(53/128).
		for ( int i = 0; i < 64; i++ ) ScaleGains[i] = (float)(Math.Sqrt( 128 ) * Math.Pow( 2, 53 / 128.0 * (i - 63) ));
		for ( int i = 1; i < 126; i++ ) NoiseGains[i] = (float)Math.Pow( 2, 53 / 128.0 * (i - 63) );
		// A resolution's coefficients span -n..n: n is the resolution itself up to 7, then 15, 31, ... 2047.
		ResolutionGains[0] = 1;
		for ( int i = 1; i < 16; i++ ) ResolutionGains[i] = 1 / ((i < 8 ? i : (1 << i - 4) - 1) + 0.5f);

		// Each rotation pass turns pairs by (2k + 1) * pi / 8n for blocks of n pairs, the direction alternating with the
		// parity of the block's set bits; the first pass also carries the transform's 1 / sqrt(128).
		for ( int stage = 0; stage < 7; stage++ )
		{
			int size = 1 << stage;
			Cosines[stage] = new float[64];
			Sines[stage] = new float[64];
			for ( int i = 0; i < 64; i++ )
			{
				double angle = Math.PI * (2 * (i % size) + 1) / (8 * size), length = stage == 0 ? Math.Sqrt( 1 / 128.0 ) : 1;
				int parity = 0;
				for ( int block = i / size; block != 0; block >>= 1 ) parity ^= block & 1;
				Cosines[stage][i] = (float)(length * Math.Cos( angle ));
				Sines[stage][i] = (float)(length * Math.Sin( angle )) * (parity == 0 ? -1 : 1);
			}
		}
	}

	// The MDCT window, as IEEE-754 bits.
	static readonly float[] Window = Array.ConvertAll( new uint[]
	{
		0x3A3504F0, 0x3B0183B8, 0x3B70C538, 0x3BBB9268, 0x3C04A809, 0x3C308200, 0x3C61284C, 0x3C8B3F17,
		0x3CA83992, 0x3CC77FBD, 0x3CE91110, 0x3D0677CD, 0x3D198FC4, 0x3D2DD35C, 0x3D434643, 0x3D59ECC1,
		0x3D71CBA8, 0x3D85741E, 0x3D92A413, 0x3DA078B4, 0x3DAEF522, 0x3DBE1C9E, 0x3DCDF27B, 0x3DDE7A1D,
		0x3DEFB6ED, 0x3E00D62B, 0x3E0A2EDA, 0x3E13E72A, 0x3E1E00B1, 0x3E287CF2, 0x3E335D55, 0x3E3EA321,
		0x3E4A4F75, 0x3E56633F, 0x3E62DF37, 0x3E6FC3D1, 0x3E7D1138, 0x3E8563A2, 0x3E8C72B7, 0x3E93B561,
		0x3E9B2AEF, 0x3EA2D26F, 0x3EAAAAAB, 0x3EB2B222, 0x3EBAE706, 0x3EC34737, 0x3ECBD03D, 0x3ED47F46,
		0x3EDD5128, 0x3EE6425C, 0x3EEF4EFF, 0x3EF872D7, 0x3F00D4A9, 0x3F0576CA, 0x3F0A1D3B, 0x3F0EC548,
		0x3F136C25, 0x3F180EF2, 0x3F1CAAC2, 0x3F213CA2, 0x3F25C1A5, 0x3F2A36E7, 0x3F2E9998, 0x3F32E705,
		0xBF371C9E, 0xBF3B37FE, 0xBF3F36F2, 0xBF431780, 0xBF46D7E6, 0xBF4A76A4, 0xBF4DF27C, 0xBF514A6F,
		0xBF547DC5, 0xBF578C03, 0xBF5A74EE, 0xBF5D3887, 0xBF5FD707, 0xBF6250DA, 0xBF64A699, 0xBF66D908,
		0xBF68E90E, 0xBF6AD7B1, 0xBF6CA611, 0xBF6E5562, 0xBF6FE6E7, 0xBF715BEF, 0xBF72B5D1, 0xBF73F5E6,
		0xBF751D89, 0xBF762E13, 0xBF7728D7, 0xBF780F20, 0xBF78E234, 0xBF79A34C, 0xBF7A5397, 0xBF7AF439,
		0xBF7B8648, 0xBF7C0ACE, 0xBF7C82C8, 0xBF7CEF26, 0xBF7D50CB, 0xBF7DA88E, 0xBF7DF737, 0xBF7E3D86,
		0xBF7E7C2A, 0xBF7EB3CC, 0xBF7EE507, 0xBF7F106C, 0xBF7F3683, 0xBF7F57CA, 0xBF7F74B6, 0xBF7F8DB6,
		0xBF7FA32E, 0xBF7FB57B, 0xBF7FC4F6, 0xBF7FD1ED, 0xBF7FDCAD, 0xBF7FE579, 0xBF7FEC90, 0xBF7FF22E,
		0xBF7FF688, 0xBF7FF9D0, 0xBF7FFC32, 0xBF7FFDDA, 0xBF7FFEED, 0xBF7FFF8F, 0xBF7FFFDF, 0xBF7FFFFC,
	}, BitConverter.UInt32BitsToSingle );
}
