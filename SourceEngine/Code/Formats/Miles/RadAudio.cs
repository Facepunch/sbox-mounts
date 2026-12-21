using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Source1;

/// <summary>
/// Pure managed C# decoder for RAD Audio (RADA) streams used by Apex Legends (Season 24+) Miles Sound System v50.
/// Implements the RADA multi-stream container and scalar RadAudio MDCT + 3-stream Huffman codec with zero native
/// dependencies or unsafe code.
/// </summary>
internal static partial class RadAudio
{
	private const int LongBlockLen = 1024;
	private const int ShortBlockLen = 128;
	private const int MaxBands = 24;
	private const int MaxCoeffs = 1024;
	private const int MaxSubbands = 72;
	private const int MaxRunlen = 240;
	private const int EndOfZerorun = 255;
	private const int CoarseRunlenThreshold = 60;
	private const int MaxFineEnergyBits = 16;
	private const int BandExponentNone = -17;
	private const int SubbandBiasCenter = 12;
	private const int NumNzMode = 4;
	private const int NumSelectorModes = 5;
	private const int NumNzSelector = 4;
	private const int NumNzHuff = 6;
	private const int MaxNzBlocks = 12;
	private const int MaxEncodedBlockBytes = 16383;
	private const int StreamHeaderSize = 128;
	private const byte RadaSyncByte = 0b01010101;
	private const int MaxValidVersion = 1;
	private const int NzModeInvert = 1 << 3;

	private const uint BlockFlag8BitParity = 1u << 0;
	private const uint BlockFlagThisShort = 1u << 1;
	private const uint BlockFlagNextShort = 1u << 2;
	private const uint BlockFlagStereo = 1u << 3;
	private const uint BlockFlagMidsideBands = 1u << 4;
	private const uint BlockFlagPredictSubbandStereo = 1u << 5;
	private const uint BlockFlagPredictExponentStereo = 1u << 6;
	private const uint BlockFlag16BitFlags = 1u << 7;
	private const uint BlockFlagDisableSubbandPredict = 1u << 10;
	private const uint BlockFlagMidsideEncoded = 1u << 11;
	private const uint BlockFlagExcessRunlengthArray = 1u << 12;
	private const uint BlockFlagExcessVbstream0Length = 1u << 13;
	private const uint BlockFlagExcessBlockBytes = 1u << 14;
	private const uint BlockFlagFinal = 1u << 15;
	private const byte StreamHeaderFlags = (byte)(BlockFlagPredictSubbandStereo | BlockFlagPredictExponentStereo);

	private static readonly int[] SampleRates = [48000, 44100, 32000, 24000];
	private static readonly int[] RateScale = [235, 256, 353, 470];
	private static readonly sbyte[] RandomTable = [-1, 1, -2, 2, -3, 3, -4, 4, -5, 5, -6, 6, -7, 7, -8, 8];
	private static readonly byte[] StreamMagic = [StreamHeaderFlags, (byte)'R', (byte)'a', (byte)'d', (byte)'A', (byte)'u', (byte)'d', 0x1A];

	private const int MaxFftLog2 = 9;
	private const int MaxFftN = 1 << MaxFftLog2;
	private const int BurstSize = 16;
	private const int BurstMask = BurstSize - 1;

	private static readonly float[] FftTwiddles;
	private static readonly float[] MdctLongTwiddles;
	private static readonly float[] MdctShortTwiddles;
	private static readonly ushort[] BitReverse;
	private static readonly RateInfo[,] RateInfos;

	private sealed class RateInfo
	{
		public int Rate;
		public int NumBands;
		public int NumQuantizedCoeffs;
		public int NumCoeffs;
		public int NumSubbands;
		public int NumQuantizedSubbands;
		public int NumBandsWithoutSubbands;
		public int[] NumCoeffsForBand;
		public int[] NumSubbandsForBand;
		public int[] FirstSubbandForBand;
		public int[] FirstCoeffForBand;
		public float[] BandScaleDecode;
	}

	static RadAudio()
	{
		FftTwiddles = new float[MaxFftN * 2];
		for ( var lev = 0; lev <= MaxFftLog2; lev++ )
		{
			var n = 1 << lev;
			var step = 2.0 * Math.PI / n;
			for ( var k = 0; k < n; k++ )
				FftTwiddles[n + k] = (float)Math.Sin( step * k );
		}

		MdctShortTwiddles = BuildMdctTwiddles( ShortBlockLen );
		MdctLongTwiddles = BuildMdctTwiddles( LongBlockLen );

		BitReverse = new ushort[MaxFftN];
		for ( var i = 0; i < MaxFftN; i++ )
			BitReverse[i] = (ushort)(BitReverse32( (uint)i ) >> (32 - MaxFftLog2));

		RateInfos = BuildRateInfos();
	}

	private static uint BitReverse32( uint n )
	{
		n = ((n & 0xAAAAAAAAu) >> 1) | ((n & 0x55555555u) << 1);
		n = ((n & 0xCCCCCCCCu) >> 2) | ((n & 0x33333333u) << 2);
		n = ((n & 0xF0F0F0F0u) >> 4) | ((n & 0x0F0F0F0Fu) << 4);
		n = ((n & 0xFF00FF00u) >> 8) | ((n & 0x00FF00FFu) << 8);
		return (n >> 16) | (n << 16);
	}

	private static float[] BuildMdctTwiddles( int n )
	{
		var tw = new float[n];
		var m = n / 2;
		var step = -Math.PI / n;
		var scale = -Math.Sqrt( Math.Sqrt( 2.0 / n ) );
		for ( var i = 0; i < m; i++ )
		{
			var phase = step * (i + 0.125);
			tw[i] = (float)(scale * Math.Cos( phase ));
			tw[i + m] = (float)(scale * Math.Sin( phase ));
		}
		return tw;
	}

	private static RateInfo MakeRateInfo( int rate, int numBands, int numQuantCoeffs, int numCoeffs, int numSubbands, int numQuantSubbands, int numNoSubbands, int[] coeffsPerBand, int[] subbandsPerBand, float[] scaleDecode )
	{
		var firstSub = new int[MaxBands];
		var firstCoeff = new int[MaxBands];
		var cfb = new int[MaxBands];
		var sfb = new int[MaxBands];
		var sd = new float[MaxBands];
		int fs = 0, fc = 0;
		for ( var i = 0; i < numBands; i++ )
		{
			cfb[i] = coeffsPerBand[i];
			sfb[i] = subbandsPerBand[i];
			sd[i] = scaleDecode[i];
			firstSub[i] = fs;
			firstCoeff[i] = fc;
			fs += sfb[i];
			fc += cfb[i];
		}
		return new RateInfo
		{
			Rate = rate,
			NumBands = numBands,
			NumQuantizedCoeffs = numQuantCoeffs,
			NumCoeffs = numCoeffs,
			NumSubbands = numSubbands,
			NumQuantizedSubbands = numQuantSubbands,
			NumBandsWithoutSubbands = numNoSubbands,
			NumCoeffsForBand = cfb,
			NumSubbandsForBand = sfb,
			FirstSubbandForBand = firstSub,
			FirstCoeffForBand = firstCoeff,
			BandScaleDecode = sd,
		};
	}

	private static RateInfo[,] BuildRateInfos()
	{
		var r = new RateInfo[2, 4];
		// Long blocks
		r[0, 0] = MakeRateInfo( 48000, 20, 800, 1024, 54, 42, 12,
			[8, 8, 8, 8, 8, 8, 8, 8, 16, 16, 16, 16, 32, 32, 48, 48, 48, 144, 160, 160],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 3, 9, 10, 10],
			[0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f, 0.000061035153f, 0.000074752490f, 0.000074752490f, 0.000074752490f, 0.000129475113f, 0.000136478760f, 0.000136478760f] );
		r[0, 1] = MakeRateInfo( 44100, 21, 864, 1024, 58, 46, 12,
			[8, 8, 8, 8, 8, 8, 8, 8, 16, 16, 16, 16, 32, 32, 32, 32, 48, 64, 144, 160, 192],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 9, 10, 12],
			[0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000074752490f, 0.000086316744f, 0.000129475113f, 0.000136478760f, 0.000149504980f] );
		r[0, 2] = MakeRateInfo( 32000, 23, 1024, 1024, 68, 56, 12,
			[8, 8, 8, 8, 8, 8, 8, 8, 16, 16, 16, 16, 32, 32, 32, 32, 32, 64, 64, 64, 96, 192, 256],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 4, 4, 4, 6, 12, 16],
			[0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000086316744f, 0.000086316744f, 0.000086316744f, 0.000105715997f, 0.000149504980f, 0.000172633489f] );
		r[0, 3] = MakeRateInfo( 24000, 23, 1024, 1024, 68, 56, 12,
			[8, 8, 8, 8, 8, 8, 8, 8, 16, 16, 16, 16, 32, 32, 32, 32, 32, 64, 80, 96, 128, 256, 112],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 4, 5, 6, 8, 16, 7],
			[0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000030517576f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000061035153f, 0.000086316744f, 0.000096505057f, 0.000105715997f, 0.000122070305f, 0.000172633489f, 0.000114186318f] );

		// Short blocks
		r[1, 0] = MakeRateInfo( 48000, 17, 112, 128, 17, 0, 0,
			[1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 16, 16, 16, 32],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
			[0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f] );
		r[1, 1] = MakeRateInfo( 44100, 17, 112, 128, 17, 0, 0,
			[1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 16, 16, 16, 32],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
			[0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f] );
		r[1, 2] = MakeRateInfo( 32000, 17, 128, 128, 17, 0, 0,
			[1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 16, 16, 32, 32],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
			[0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000043158372f, 0.000043158372f, 0.000061035153f, 0.000061035153f] );
		r[1, 3] = MakeRateInfo( 24000, 18, 128, 128, 18, 0, 0,
			[1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 16, 16, 16, 16, 32],
			[1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1],
			[0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000010789593f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000015258788f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000021579186f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000043158372f, 0.000061035153f] );
		return r;
	}

	/// <summary>Returns the declared total file size from a RadAFileHeader, or 0 if invalid.</summary>
	public static long GetFileSize( ReadOnlySpan<byte> header )
	{
		if ( header.Length < 40 )
			return 0;
		var tag = BinaryPrimitives.ReadUInt32LittleEndian( header );
		if ( tag != 0x52414441u && tag != 0x41444152u ) // 'RADA' / 'ADAR'
			return 0;
		return (long)BinaryPrimitives.ReadUInt64LittleEndian( header[24..] );
	}

	/// <summary>Decodes a complete RADA container into interleaved 16-bit PCM.</summary>
	public static BinkAudio.Pcm? Decode( ReadOnlySpan<byte> fileData )
	{
		if ( fileData.Length < 40 )
			return null;

		var tag = BinaryPrimitives.ReadUInt32LittleEndian( fileData );
		if ( tag != 0x52414441u && tag != 0x41444152u )
			return null;

		var version = fileData[8];
		var channels = fileData[9];
		var radaHeaderBytes = BinaryPrimitives.ReadUInt16LittleEndian( fileData[10..] );
		var bitsSeekBytes = fileData[13];
		var bitsSeekSamples = fileData[14];
		var rateEnum = fileData[15];
		var frameCount = BinaryPrimitives.ReadUInt64LittleEndian( fileData[16..] );
		var seekEntryCount = BinaryPrimitives.ReadUInt16LittleEndian( fileData[32..] );

		if ( version > 1 || channels == 0 || channels > 32 )
			return null;

		var sampleRate = rateEnum switch
		{
			0 => 24000,
			1 => 32000,
			2 => 44100,
			3 => 48000,
			_ => 0,
		};
		if ( sampleRate == 0 || frameCount == 0 || frameCount > (ulong)(int.MaxValue / Math.Max( 1, (int)channels )) )
			return null;

		var streamCount = (channels + 1) >> 1;
		var seekHeaderBytes = seekEntryCount != 0 ? 64 : 0;
		var seekTableBytes = seekEntryCount != 0
			? 8 * (((bitsSeekBytes + bitsSeekSamples) * seekEntryCount + 63) / 64)
			: 0;

		var headerPos = 40 + seekHeaderBytes;
		var blocksStart = headerPos + radaHeaderBytes + seekTableBytes;
		if ( blocksStart > fileData.Length )
			return null;

		var decoders = new StreamDecoder[streamCount];
		var remHeader = (int)radaHeaderBytes;
		for ( var s = 0; s < streamCount; s++ )
		{
			if ( remHeader < StreamHeaderSize || headerPos + StreamHeaderSize > fileData.Length )
				return null;
			var dec = StreamDecoder.Open( fileData.Slice( headerPos, remHeader ), out var hdrUsed );
			if ( dec == null || hdrUsed <= 0 || hdrUsed > remHeader )
				return null;
			decoders[s] = dec;
			headerPos += hdrUsed;
			remHeader -= hdrUsed;
		}

		var totalFrames = (int)frameCount;
		var pcm = new short[totalFrames * channels];
		var outCh0 = new float[LongBlockLen];
		var outCh1 = new float[LongBlockLen];
		var streamScratch = new float[streamCount * 2][];
		for ( var i = 0; i < streamScratch.Length; i++ )
			streamScratch[i] = new float[LongBlockLen];

		var pos = blocksStart;
		var writtenFrames = 0;

		while ( pos < fileData.Length && writtenFrames < totalFrames )
		{
			if ( fileData[pos] != RadaSyncByte )
				break;
			pos++;

			if ( streamCount > 1 )
			{
				if ( pos + 2 > fileData.Length )
					break;
				pos += 2; // multi_stream_bytes
			}

			var blockFrames = 0;
			var failed = false;
			var atEof = false;

			for ( var s = 0; s < streamCount; s++ )
			{
				var got = decoders[s].DecodeChunk( fileData[pos..], out var consumed, streamScratch[s * 2], streamScratch[s * 2 + 1] );
				if ( got == -1 )
				{
					atEof = true;
					break;
				}
				if ( got < 0 || consumed <= 0 || pos + consumed > fileData.Length )
				{
					failed = true;
					break;
				}
				if ( s == 0 ) blockFrames = got;
				else if ( got != blockFrames ) { failed = true; break; }
				pos += consumed;
			}

			if ( atEof || failed )
				break;

			if ( blockFrames <= 0 )
				continue;

			var toWrite = Math.Min( blockFrames, totalFrames - writtenFrames );
			for ( var f = 0; f < toWrite; f++ )
			{
				var baseIdx = (writtenFrames + f) * channels;
				for ( var c = 0; c < channels; c++ )
				{
					var v = streamScratch[c][f] * 32767f;
					pcm[baseIdx + c] = (short)Math.Clamp( (int)MathF.Round( v ), short.MinValue, short.MaxValue );
				}
			}
			writtenFrames += toWrite;
		}

		if ( writtenFrames <= 0 )
			return null;

		if ( writtenFrames < totalFrames )
		{
			var trimmed = new short[writtenFrames * channels];
			Array.Copy( pcm, trimmed, trimmed.Length );
			pcm = trimmed;
		}

		return new BinkAudio.Pcm( pcm, channels, sampleRate );
	}

	// =========================================================================
	// Scalar IMDCT (standard RAD Audio MDCT synthesis)
	// =========================================================================

	private static int BurstSwizzle( int i ) => i + (i & ~BurstMask);
	private static uint BurstSwizzleU( uint i ) => i + (i & ~(uint)BurstMask);

	private static void Radix2Bfly( ref float ar, ref float ai, ref float br, ref float bi )
	{
		float inAr = ar, inAi = ai;
		ar = inAr + br;
		ai = inAi + bi;
		br = inAr - br;
		bi = inAi - bi;
	}

	private static void Radix2Twiddle( ref float ar, ref float ai, ref float br, ref float bi, float wr, float wi )
	{
		float btr = br * wr - bi * wi;
		float bti = bi * wr + br * wi;
		float inAr = ar, inAi = ai;
		ar = inAr + btr;
		ai = inAi + bti;
		br = inAr - btr;
		bi = inAi - bti;
	}

	private static void Dft4BflyPermuted( ref float ar, ref float ai, ref float br, ref float bi, ref float cr, ref float ci, ref float dr, ref float di )
	{
		Radix2Bfly( ref ar, ref ai, ref br, ref bi );
		Radix2Bfly( ref cr, ref ci, ref dr, ref di );
		Radix2Bfly( ref ar, ref ai, ref cr, ref ci );
		float inBr = br, inBi = bi, inDr = dr, inDi = di;
		br = inBr + inDi;
		bi = inBi - inDr;
		dr = inBr - inDi;
		di = inBi + inDr;
	}

	private static int BitrevInitialRadix4( float[] dst, float[] src, int n )
	{
		var nBits = BitOperations.TrailingZeroCount( (uint)n );
		var shiftAmt = MaxFftLog2 - nBits;
		var step = n / 4;

		var inA = 0;
		var inB = BurstSwizzle( 2 * step );
		var inC = BurstSwizzle( 1 * step );
		var inD = BurstSwizzle( 3 * step );

		for ( var i = 0; i < n; i += 4 )
		{
			var isw = BurstSwizzle( i );
			var j = BitReverse[i] >> shiftAmt;
			var jsw = BurstSwizzle( j );

			float ar = src[inA + jsw], ai = src[inA + jsw + BurstSize];
			float br = src[inB + jsw], bi = src[inB + jsw + BurstSize];
			float cr = src[inC + jsw], ci = src[inC + jsw + BurstSize];
			float dr = src[inD + jsw], di = src[inD + jsw + BurstSize];

			Dft4BflyPermuted( ref ar, ref ai, ref br, ref bi, ref cr, ref ci, ref dr, ref di );

			dst[isw + 0] = ar; dst[isw + 0 + BurstSize] = ai;
			dst[isw + 1] = br; dst[isw + 1 + BurstSize] = bi;
			dst[isw + 2] = cr; dst[isw + 2 + BurstSize] = ci;
			dst[isw + 3] = dr; dst[isw + 3 + BurstSize] = di;
		}

		if ( (nBits & 1) != 0 )
		{
			var swizN = (uint)BurstSwizzle( n );
			var outB = BurstSwizzle( 4 );
			var swizDec = BurstSwizzleU( ~4u );

			for ( uint j = 0; j < swizN; j = (j - swizDec) & swizDec )
			{
				var ji = (int)j;
				float ar = dst[ji], ai = dst[ji + BurstSize];
				float br = dst[outB + ji], bi = dst[outB + ji + BurstSize];
				var k = (int)(j & 3);
				Radix2Twiddle( ref ar, ref ai, ref br, ref bi, FftTwiddles[8 + 2 + k], FftTwiddles[8 + 4 + k] );
				dst[ji] = ar; dst[ji + BurstSize] = ai;
				dst[outB + ji] = br; dst[outB + ji + BurstSize] = bi;
			}
			return 8;
		}
		return 4;
	}

	private static void FftSinglePassNeg( float[] buf, int step, int swizN )
	{
		var tw1i = step * 2 + step; // Negative sign advances sine by half phase
		var tw1r = step * 2 + step / 2;
		var tw2i = step * 4 + step * 2;
		var tw2r = step * 4 + step;

		var twiddleMask = step - 1;
		var swizDec = BurstSwizzleU( ~(uint)(3 * step) );
		var outB = BurstSwizzle( 1 * step );
		var outC = BurstSwizzle( 2 * step );
		var outD = BurstSwizzle( 3 * step );
		// Negative sign swaps outWrB/outWrD back to outB/outD!

		uint j = 0;
		var k = 0;
		while ( j < (uint)swizN )
		{
			var ji = (int)j;
			float ar = buf[ji], ai = buf[ji + BurstSize];
			float br = buf[outB + ji], bi = buf[outB + ji + BurstSize];
			float cr = buf[outC + ji], ci = buf[outC + ji + BurstSize];
			float dr = buf[outD + ji], di = buf[outD + ji + BurstSize];

			float w0r = FftTwiddles[tw1r + k], w0i = FftTwiddles[tw1i + k];
			Radix2Twiddle( ref ar, ref ai, ref br, ref bi, w0r, w0i );
			Radix2Twiddle( ref cr, ref ci, ref dr, ref di, w0r, w0i );

			float w1r = FftTwiddles[tw2r + k], w1i = FftTwiddles[tw2i + k];
			Radix2Twiddle( ref ar, ref ai, ref cr, ref ci, w1r, w1i );
			buf[ji] = ar; buf[ji + BurstSize] = ai;
			buf[outC + ji] = cr; buf[outC + ji + BurstSize] = ci;

			Radix2Twiddle( ref bi, ref br, ref di, ref dr, w1i, w1r );
			buf[outB + ji] = br; buf[outB + ji + BurstSize] = bi;
			buf[outD + ji] = dr; buf[outD + ji + BurstSize] = di;

			j = (j - swizDec) & swizDec;
			k = (k + 1) & twiddleMask;
		}
	}

	private static void ImdctOnlyMiddle( float[] signalBoth, float[] mdctCoef, int n )
	{
		var m1 = n >> 2;
		var m2 = n >> 1;
		var tw = n == LongBlockLen ? MdctLongTwiddles : MdctShortTwiddles;

		// Pre-FFT
		for ( var i = 0; i < m1; i++ )
		{
			var j = m2 - 1 - i;
			var isw = BurstSwizzle( i );
			var jsw = BurstSwizzle( j );

			float wr0 = tw[i], wi0 = tw[m2 + i];
			float wr1 = tw[j], wi1 = tw[m2 + j];

			float re0 = mdctCoef[i * 2], im1 = mdctCoef[i * 2 + 1];
			float re1 = mdctCoef[j * 2], im0 = mdctCoef[j * 2 + 1];

			signalBoth[isw] = wr0 * re0 - wi0 * im0;
			signalBoth[isw + BurstSize] = wr0 * im0 + wi0 * re0;
			signalBoth[jsw] = wr1 * re1 - wi1 * im1;
			signalBoth[jsw + BurstSize] = wr1 * im1 + wi1 * re1;
		}

		// Size-N/2 negative complex FFT: signalBoth -> mdctCoef
		var swizM2 = BurstSwizzle( m2 );
		var initialStep = BitrevInitialRadix4( mdctCoef, signalBoth, m2 );
		for ( var step = initialStep; step <= m2 / 4; step *= 4 )
			FftSinglePassNeg( mdctCoef, step, swizM2 );

		// Post-FFT: mdctCoef -> signal0 (0..m2-1), signal1 (m2..n-1)
		for ( var i = 0; i < m1; i++ )
		{
			var j = m2 - 1 - i;
			var isw = BurstSwizzle( i );
			var jsw = BurstSwizzle( j );

			float w0r = tw[i], w0i = tw[m2 + i];
			float w1r = tw[j], w1i = tw[m2 + j];

			float re0 = mdctCoef[isw], im0 = mdctCoef[isw + BurstSize];
			float re1 = mdctCoef[jsw], im1 = mdctCoef[jsw + BurstSize];

			signalBoth[i * 2] = w0r * im0 + w0i * re0;
			signalBoth[i * 2 + 1] = w1i * im1 - w1r * re1;
			signalBoth[m2 + m2 - 2 - i * 2] = w1r * im1 + w1i * re1;
			signalBoth[m2 + m2 - 1 - i * 2] = w0i * im0 - w0r * re0;
		}
	}

	// =========================================================================
	// Per-stream RadAudio Decoder (mono or stereo pair)
	// =========================================================================

	private sealed class NzBlockModeDesc
	{
		public byte Num8ByteChunks;
		public readonly byte[] HuffTableForChunk = new byte[MaxNzBlocks];
		public readonly byte[] InvertChunk = new byte[MaxNzBlocks];
		public readonly byte[] NumChunksPerHuff = new byte[NumNzHuff];
		public readonly byte[,] SourcePos = new byte[3, MaxNzBlocks];

		public void ComputePackOrder()
		{
			Array.Clear( NumChunksPerHuff );
			for ( var i = 0; i < Num8ByteChunks; i++ )
				NumChunksPerHuff[HuffTableForChunk[i]]++;

			Span<byte> pos = stackalloc byte[NumNzHuff];
			pos[0] = 0;
			for ( var i = 1; i < NumNzHuff; i++ )
				pos[i] = (byte)(pos[i - 1] + NumChunksPerHuff[i - 1]);
			for ( var i = 0; i < Num8ByteChunks; i++ )
			{
				var ht = HuffTableForChunk[i];
				SourcePos[0, i] = pos[ht]++;
			}

			pos[0] = 0;
			for ( var i = 1; i < NumNzHuff; i++ )
				pos[i] = (byte)(pos[i - 1] + 2 * NumChunksPerHuff[i - 1]);
			for ( var c = 0; c < 2; c++ )
			{
				for ( var i = 0; i < Num8ByteChunks; i++ )
				{
					var ht = HuffTableForChunk[i];
					SourcePos[1 + c, i] = pos[ht]++;
				}
			}
		}
	}

	private struct BitStream
	{
		public int Base;
		public int End;
		public int ReadPosBits;
		public uint TotalBits;
	}

	private struct BlockHeader
	{
		public bool FinalBlock;
		public bool ThisBlockShort;
		public bool NextBlockShort;
		public bool MidSideEncoded;
		public int NumChannelsEncoded;
		public bool DisableFinalSubbandPredict;
		public bool PredictStereoSubband;
		public bool PredictStereoExponent;
		public bool MidSideBands;
		public int NonzeroBitarrayMode;
		public uint BlockBytes;
		public uint NumRunlengthArray;
		public uint Vbstream0Length;
		public uint FinalSamplesDiscard;
	}

	private sealed class BlockData
	{
		public readonly int[] BandExponent = new int[MaxBands];
		public readonly byte[] BandMantissaBitcount = new byte[MaxBands];
		public readonly ushort[] QuantizedSubbands = new ushort[MaxSubbands + 8];
		public readonly sbyte[] QuantizedCoeff = new sbyte[MaxCoeffs];
		public readonly float[] DequantizedCoeff = new float[MaxCoeffs];
	}

	private sealed class StreamDecoder
	{
		private bool _currentBlockShort;
		private bool _lastBlockShort = true;
		private int _samprateMode;
		private int _numChannels;
		private uint _blockNumber;
		private bool _atEof;
		private bool _postSeek = true;

		private readonly byte[] _subbandPredictedSum = new byte[MaxBands];
		private readonly sbyte[,,] _mantissaParam = new sbyte[2, MaxBands, 2];
		private readonly sbyte[] _subbandBias = new sbyte[MaxBands];
		private readonly ushort[,] _bytesBias = new ushort[2, 3];
		private readonly RateInfo[] _info = new RateInfo[2];
		private readonly NzBlockModeDesc[] _nzDesc = new NzBlockModeDesc[NumNzMode];
		private readonly byte[,] _nzSelectors = new byte[NumNzSelector, NumSelectorModes];

		private readonly short[][] _prevRight = [new short[LongBlockLen / 2], new short[LongBlockLen / 2]];
		private readonly float[] _restoreScale = new float[2];

		// Reusable per-block scratch arrays
		private readonly BlockData[] _bd = [new BlockData(), new BlockData()];
		private readonly byte[] _bandExponents = new byte[64];
		private readonly ushort[] _mantissa = new ushort[MaxBands * 2 + 16];
		private readonly byte[] _subbandValue = new byte[2 * MaxSubbands];
		private readonly byte[] _subbandCorrection = new byte[2 * MaxBands];
		private readonly byte[] _subbandStereoCorrect = new byte[MaxSubbands];
		private readonly sbyte[] _nonzeroCoeffs = new sbyte[2 * 1024 + 32];
		private readonly byte[] _runlengthData = new byte[2 * 1025 + 18];
		private readonly byte[] _nonzeroFlagbits = new byte[2 * 128 + 16];
		private readonly byte[] _huffbits = new byte[2048];
		private readonly byte[] _coeffPairs = new byte[2 * 1024 + 16];
		private readonly sbyte[] _bigCoeffs = new sbyte[2 * 1024 + 16];
		private readonly float[] _bandEnergy = new float[40];
		private readonly float[] _subbandEnergy = new float[MaxSubbands + 16];
		private readonly float[] _rawdata = new float[MaxCoeffs];

		public static StreamDecoder Open( ReadOnlySpan<byte> rawHeader, out int headerSize )
		{
			headerSize = 0;
			if ( rawHeader.Length < StreamHeaderSize )
				return null;
			for ( var i = 0; i < 8; i++ )
				if ( rawHeader[i] != StreamMagic[i] )
					return null;

			var version = BinaryPrimitives.ReadUInt32LittleEndian( rawHeader[8..] );
			var sampleRate = BinaryPrimitives.ReadUInt16LittleEndian( rawHeader[12..] );
			var bytesBias = BinaryPrimitives.ReadUInt16LittleEndian( rawHeader[14..] );
			var numChannels = rawHeader[16];

			if ( version > MaxValidVersion || numChannels < 1 || numChannels > 2 )
				return null;

			var rateMode = Array.IndexOf( SampleRates, sampleRate );
			if ( rateMode < 0 )
				return null;

			var ds = new StreamDecoder
			{
				_numChannels = numChannels,
				_samprateMode = rateMode,
				_postSeek = true,
				_lastBlockShort = true,
			};
			ds._info[0] = RateInfos[0, rateMode];
			ds._info[1] = RateInfos[1, rateMode];

			ds._bytesBias[0, 2] = bytesBias;
			ds._bytesBias[0, 1] = (ushort)(bytesBias >> 1);

			// Unpack nzmode_data1 (offset 17, 2 bytes)
			Span<byte> nzNum64 = stackalloc byte[NumNzMode];
			for ( var i = 0; i < NumNzMode / 2; i++ )
			{
				var b = rawHeader[17 + i];
				nzNum64[2 * i] = (byte)(b & 15);
				nzNum64[2 * i + 1] = (byte)(b >> 4);
			}
			for ( var i = 0; i < NumNzMode; i++ )
				if ( nzNum64[i] > MaxNzBlocks )
					return null;

			// Unpack nzmode_data2 (offset 19, 5 bytes)
			for ( var i = 0; i < NumSelectorModes; i++ )
			{
				var v = rawHeader[19 + i];
				for ( var j = 0; j < 4; j++ )
					ds._nzSelectors[j, i] = (byte)((v >> (2 * j)) & 3);
			}

			// Unpack nzmode_data3 (offset 24, 18 bytes)
			for ( var i = 0; i < NumNzMode; i++ )
			{
				ds._nzDesc[i] = new NzBlockModeDesc { Num8ByteChunks = nzNum64[i] };
				if ( i < NumNzMode - 1 )
				{
					for ( var j = 0; j < MaxNzBlocks / 2; j++ )
					{
						var v = rawHeader[24 + i * (MaxNzBlocks / 2) + j];
						byte h0 = (byte)(v & 15), h1 = (byte)(v >> 4);
						ds._nzDesc[i].HuffTableForChunk[j * 2] = (byte)(h0 & ~NzModeInvert);
						ds._nzDesc[i].InvertChunk[j * 2] = (byte)((h0 & NzModeInvert) != 0 ? 1 : 0);
						ds._nzDesc[i].HuffTableForChunk[j * 2 + 1] = (byte)(h1 & ~NzModeInvert);
						ds._nzDesc[i].InvertChunk[j * 2 + 1] = (byte)((h1 & NzModeInvert) != 0 ? 1 : 0);
						if ( ds._nzDesc[i].HuffTableForChunk[j * 2] >= NumNzHuff || ds._nzDesc[i].HuffTableForChunk[j * 2 + 1] >= NumNzHuff )
							return null;
					}
					ds._nzDesc[i].ComputePackOrder();
				}
			}

			// subband_predicted_sum (offset 42, 24 bytes)
			for ( var i = 0; i < MaxBands; i++ )
				ds._subbandPredictedSum[i] = rawHeader[42 + i];

			// mantissa_param[2][6][2] (offset 66, 24 bytes) expanded x4
			for ( var i = 0; i < MaxBands / 4; i++ )
			{
				var m00 = (sbyte)rawHeader[66 + i * 2];
				var m01 = (sbyte)rawHeader[66 + i * 2 + 1];
				var m10 = (sbyte)rawHeader[66 + 12 + i * 2];
				var m11 = (sbyte)rawHeader[66 + 12 + i * 2 + 1];
				for ( var j = 0; j < 4; j++ )
				{
					ds._mantissaParam[0, i * 4 + j, 0] = m00;
					ds._mantissaParam[0, i * 4 + j, 1] = m01;
					ds._mantissaParam[1, i * 4 + j, 0] = m10;
					ds._mantissaParam[1, i * 4 + j, 1] = m11;
				}
			}

			var bi = ds._info[0];
			for ( var i = 0; i < bi.NumBands; i++ )
			{
				ds._subbandBias[i] = bi.NumSubbandsForBand[i] != 1
					? (sbyte)(SubbandBiasCenter - (ds._subbandPredictedSum[i] / bi.NumSubbandsForBand[i]))
					: (sbyte)-1;
			}

			headerSize = StreamHeaderSize;
			return ds;
		}

		private int DecodeBlockHeader( ReadOnlySpan<byte> buf, out BlockHeader bh )
		{
			bh = default;
			if ( buf.Length < 4 ) return -2;

			var offset = 0;
			ushort flags = buf[offset++];
			if ( flags == StreamHeaderFlags ) return -4;
			if ( (BitOperations.PopCount( flags ) & 1) == 0 ) return -3;

			if ( (flags & BlockFlag16BitFlags) != 0 )
				flags |= (ushort)(buf[offset++] << 8);

			var headerLen = offset
				+ ((flags & BlockFlagExcessBlockBytes) != 0 ? 2 : 1)
				+ ((flags & BlockFlagExcessRunlengthArray) != 0 ? 2 : 1)
				+ ((flags & BlockFlagExcessVbstream0Length) != 0 ? 2 : 1)
				+ ((flags & BlockFlagFinal) != 0 ? 2 : 0);

			if ( headerLen > buf.Length ) return -2;

			bh.ThisBlockShort = (flags & BlockFlagThisShort) != 0;
			bh.NextBlockShort = (flags & BlockFlagNextShort) != 0;
			bh.NumChannelsEncoded = (flags & BlockFlagStereo) != 0 ? 2 : 1;
			bh.PredictStereoSubband = (flags & BlockFlagPredictSubbandStereo) != 0;
			bh.PredictStereoExponent = (flags & BlockFlagPredictExponentStereo) != 0;
			bh.NonzeroBitarrayMode = (flags >> 8) & 3;
			bh.FinalBlock = (flags & BlockFlagFinal) != 0;
			bh.DisableFinalSubbandPredict = (flags & BlockFlagDisableSubbandPredict) != 0;
			bh.MidSideEncoded = (flags & BlockFlagMidsideEncoded) != 0;
			bh.MidSideBands = (flags & BlockFlagMidsideBands) != 0;

			ushort blockBytes, numRunlen, vb0Len;
			if ( (flags & BlockFlagExcessBlockBytes) == 0 )
			{
				blockBytes = buf[offset++];
			}
			else
			{
				blockBytes = BinaryPrimitives.ReadUInt16LittleEndian( buf[offset..] );
				if ( blockBytes < 256 ) return -3;
				offset += 2;
			}

			if ( (flags & BlockFlagExcessRunlengthArray) == 0 )
			{
				numRunlen = buf[offset++];
			}
			else
			{
				numRunlen = BinaryPrimitives.ReadUInt16LittleEndian( buf[offset..] );
				if ( numRunlen < 256 ) return -3;
				offset += 2;
			}

			if ( (flags & BlockFlagExcessVbstream0Length) == 0 )
			{
				vb0Len = buf[offset++];
			}
			else
			{
				vb0Len = BinaryPrimitives.ReadUInt16LittleEndian( buf[offset..] );
				if ( vb0Len < 256 ) return -3;
				offset += 2;
			}

			if ( bh.FinalBlock )
			{
				bh.FinalSamplesDiscard = BinaryPrimitives.ReadUInt16LittleEndian( buf[offset..] );
				offset += 2;
			}

			bh.BlockBytes = (ushort)(blockBytes + _bytesBias[bh.ThisBlockShort ? 1 : 0, bh.NumChannelsEncoded]);
			bh.NumRunlengthArray = numRunlen;
			bh.Vbstream0Length = vb0Len;
			return offset;
		}

		private static uint ReadVbBits( ReadOnlySpan<byte> mem, ref BitStream s, int bitlength, ref bool error )
		{
			if ( (uint)s.ReadPosBits + (uint)bitlength > s.TotalBits )
			{
				error = true;
				return 0;
			}
			if ( bitlength == 0 ) return 0;

			var firstByte = s.Base + (s.ReadPosBits >> 3);
			uint bits;
			if ( firstByte + 4 <= s.End )
			{
				bits = BinaryPrimitives.ReadUInt32LittleEndian( mem[firstByte..] );
			}
			else
			{
				bits = 0;
				var shift = 0;
				for ( var p = firstByte; p < s.End && shift < 32; p++, shift += 8 )
					bits |= (uint)mem[p] << shift;
			}

			bits >>= (s.ReadPosBits & 7);
			bits &= (1u << bitlength) - 1u;
			s.ReadPosBits += bitlength;
			return bits;
		}

		private static void DecodeHuffArray( ReadOnlySpan<byte> mem, ref BitStream s0, ref BitStream s1, ref BitStream s2, HuffEntry[] huff, byte[] dst, int dstOffset, int length, ref bool error )
		{
			if ( length <= 0 || error )
				return;

			int in0 = s0.Base + (s0.ReadPosBits >> 3);
			uint bitc0 = (uint)((0 - s0.ReadPosBits) & 7);
			uint bits0 = bitc0 == 0 ? 0u : (uint)(mem[in0++] >> (int)(8 - bitc0));

			int in2 = s2.Base + (s2.ReadPosBits >> 3);
			uint bitc2 = (uint)((0 - s2.ReadPosBits) & 7);
			uint bits2 = bitc2 == 0 ? 0u : (uint)(mem[in2++] >> (int)(8 - bitc2));

			int in1 = s1.Base - (s1.ReadPosBits >> 3);
			uint bitc1 = (uint)((0 - s1.ReadPosBits) & 7);
			uint bits1 = bitc1 == 0 ? 0u : (uint)(mem[--in1] >> (int)(8 - bitc1));

			if ( in0 > in2 ) { error = true; return; }

			var dp = dstOffset;
			var dend = dstOffset + length;

			// 32-bit bulk loop (2 triples = 6 symbols per refill)
			if ( in1 - in2 >= 4 && dend - dp >= 6 )
			{
				in1 -= 4;
				var bulkEnd = dend - 5;
				while ( dp < bulkEnd )
				{
					if ( in0 > in2 || in2 > in1 )
						break;

					bits0 |= BinaryPrimitives.ReadUInt32LittleEndian( mem[in0..] ) << (int)bitc0;
					in0 += (int)((31u - bitc0) >> 3);
					bitc0 |= 24;

					bits1 |= BinaryPrimitives.ReadUInt32BigEndian( mem[in1..] ) << (int)bitc1;
					in1 -= (int)((31u - bitc1) >> 3);
					bitc1 |= 24;

					bits2 |= BinaryPrimitives.ReadUInt32LittleEndian( mem[in2..] ) << (int)bitc2;
					in2 += (int)((31u - bitc2) >> 3);
					bitc2 |= 24;

					HuffEntry e;
					e = huff[bits0 & 2047u]; bits0 >>= e.Length; bitc0 -= e.Length; dst[dp++] = e.Symbol;
					e = huff[bits1 & 2047u]; bits1 >>= e.Length; bitc1 -= e.Length; dst[dp++] = e.Symbol;
					e = huff[bits2 & 2047u]; bits2 >>= e.Length; bitc2 -= e.Length; dst[dp++] = e.Symbol;

					e = huff[bits0 & 2047u]; bits0 >>= e.Length; bitc0 -= e.Length; dst[dp++] = e.Symbol;
					e = huff[bits1 & 2047u]; bits1 >>= e.Length; bitc1 -= e.Length; dst[dp++] = e.Symbol;
					e = huff[bits2 & 2047u]; bits2 >>= e.Length; bitc2 -= e.Length; dst[dp++] = e.Symbol;
				}
				in1 += 4;
				in0 -= (int)(bitc0 >> 3); bitc0 &= 7;
				in1 += (int)(bitc1 >> 3); bitc1 &= 7;
				in2 -= (int)(bitc2 >> 3); bitc2 &= 7;
			}

			// Precise finish loop
			while ( dp < dend )
			{
				if ( in2 - in0 > 1 )
					bits0 |= (uint)BinaryPrimitives.ReadUInt16LittleEndian( mem[in0..] ) << (int)bitc0;
				else if ( in2 - in0 == 1 )
					bits0 |= (uint)mem[in0] << (int)bitc0;

				var e0 = huff[bits0 & 2047u];
				bits0 >>= e0.Length;
				bitc0 -= e0.Length;
				dst[dp++] = e0.Symbol;
				in0 += (int)((7u - bitc0) >> 3);
				bitc0 &= 7;

				if ( dp >= dend ) break;

				if ( in1 - in2 > 1 )
				{
					bits1 |= (uint)BinaryPrimitives.ReadUInt16BigEndian( mem[(in1 - 2)..] ) << (int)bitc1;
					bits2 |= (uint)BinaryPrimitives.ReadUInt16LittleEndian( mem[in2..] ) << (int)bitc2;
				}
				else if ( in1 - in2 == 1 )
				{
					bits1 |= (uint)mem[in2] << (int)bitc1;
					bits2 |= (uint)mem[in2] << (int)bitc2;
				}

				var e1 = huff[bits1 & 2047u];
				bits1 >>= e1.Length;
				bitc1 -= e1.Length;
				dst[dp++] = e1.Symbol;
				in1 -= (int)((7u - bitc1) >> 3);
				bitc1 &= 7;

				if ( dp >= dend ) break;

				var e2 = huff[bits2 & 2047u];
				bits2 >>= e2.Length;
				bitc2 -= e2.Length;
				dst[dp++] = e2.Symbol;
				in2 += (int)((7u - bitc2) >> 3);
				bitc2 &= 7;

				if ( in0 > in2 || in2 > in1 ) { error = true; return; }
			}

			if ( dp != dend ) { error = true; return; }

			s0.ReadPosBits = 8 * (in0 - s0.Base) - (int)bitc0;
			s2.ReadPosBits = 8 * (in2 - s2.Base) - (int)bitc2;
			s1.ReadPosBits = 8 * (s1.Base - in1) - (int)bitc1;
		}

		private static uint Lcg( uint v ) => unchecked(v * 2147001325u + 715136305u);

		private void ComputeMantissaBitcount( int isShort, int[] exponents, byte[] outBitcount )
		{
			var info = _info[isShort];
			var rScale = RateScale[_samprateMode];
			var limit = Math.Min( 12 * rScale, 16 * 256 );

			for ( var j = 0; j < info.NumBands; j++ )
			{
				var beLog2 = exponents[j];
				int mantissaBits;
				if ( beLog2 == BandExponentNone )
				{
					mantissaBits = 0;
				}
				else
				{
					var baseBits = _mantissaParam[isShort, j, 0] << 5;
					var bitsForEnergy = beLog2 * _mantissaParam[isShort, j, 1];
					mantissaBits = ((baseBits + bitsForEnergy) * rScale) >> 8;
				}
				if ( mantissaBits < 0 ) mantissaBits = 0;
				if ( mantissaBits > limit ) mantissaBits = limit;
				outBitcount[j] = (byte)(mantissaBits >> 8);
			}
		}

		private static bool DistributeNonzeroCoeffs(
			sbyte[] quantCoeff, int numCoeff,
			byte[] runlenData, ref int curRunlen,
			sbyte[] nzCoeffs, ref int curNz,
			byte[] nzFlagbits, int flagbitsBase, int numFlagbits )
		{
			var k = 0;
			if ( numFlagbits > 0 )
			{
				Array.Clear( quantCoeff, 0, numFlagbits );
				var pos = flagbitsBase;
				for ( var i = 0; i < numFlagbits; i += 64 )
				{
					var flags = BinaryPrimitives.ReadUInt64LittleEndian( nzFlagbits.AsSpan( pos ) );
					pos += 8;
					while ( flags != 0 )
					{
						var dist = BitOperations.TrailingZeroCount( flags );
						quantCoeff[i + dist] = nzCoeffs[curNz++];
						flags &= flags - 1;
					}
				}
				k = numFlagbits;
			}

			Array.Clear( quantCoeff, k, numCoeff - k );
			while ( true )
			{
				var rl = runlenData[curRunlen++];
				if ( rl == EndOfZerorun )
					break;
				k += rl;
				if ( rl < MaxRunlen )
				{
					if ( k >= numCoeff )
						return false;
					quantCoeff[k] = nzCoeffs[curNz++];
					k++;
				}
			}
			return true;
		}

		private void DecodeChannelBeforeImdct( BlockData bd, uint randSeed, int mantissaOffset )
		{
			var isShort = _currentBlockShort;
			var info = _info[isShort ? 1 : 0];

			// Band energy
			for ( var j = 0; j < info.NumBands; j++ )
			{
				var pe = _mantissa[mantissaOffset + j] / (float)(1 << MaxFineEnergyBits);
				var fe = (0.34375f * pe + 0.65625f) * pe + 1.0f;
				var ce = bd.BandExponent[j] == BandExponentNone ? 0f : (float)(1 << (bd.BandExponent[j] + 16));
				_bandEnergy[j] = (fe * ce) * info.BandScaleDecode[j];
			}

			// Subband energy (long blocks)
			if ( !isShort )
			{
				var j = 0;
				while ( j < info.NumBands && info.NumSubbandsForBand[j] == 1 )
				{
					_subbandEnergy[j] = _bandEnergy[j];
					j++;
				}
				var start = j;
				for ( ; j < info.NumBands; j++ )
				{
					var num = info.NumSubbandsForBand[j];
					var sum = 0;
					for ( var i = 0; i < num; i++ )
					{
						var q = bd.QuantizedSubbands[start + i];
						sum += q * q;
					}
					var scale = sum > 0 ? _bandEnergy[j] / MathF.Sqrt( sum ) : 0f;
					for ( var i = 0; i < num; i++ )
						_subbandEnergy[start + i] = scale * bd.QuantizedSubbands[start + i];
					start += num;
				}
			}

			var randval = Lcg( unchecked((randSeed + (randSeed >> 5)) * 0x27d4eb2du) );
			var qc = bd.QuantizedCoeff;
			var coeffs = bd.DequantizedCoeff;

			if ( !isShort )
			{
				// Randomize empty subbands
				var r2 = (uint)(((randval + 5000UL) * 0xc4ceb9fe1a85ec53UL) >> 33);
				uint rs0 = randval, rs1 = r2, rs2 = randval ^ 0x55555555u, rs3 = r2 ^ 0x55555555u;

				var cb = 0;
				var j = 0;
				for ( ; j < info.NumSubbands && info.NumCoeffsForBand[j] == 8; j++ )
				{
					var any = 0;
					for ( var i = 0; i < 8; i++ ) any |= (byte)qc[cb + i];
					if ( any == 0 )
					{
						var rb = rs0 >> 4; rs0 = Lcg( rs0 );
						for ( var i = 0; i < 4; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 8; }
						rb = rs1 >> 4; rs1 = Lcg( rs1 );
						for ( var i = 4; i < 8; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 8; }
					}
					cb += 8;
				}
				for ( ; j < info.NumSubbands; j++ )
				{
					var any = 0;
					for ( var i = 0; i < 16; i++ ) any |= (byte)qc[cb + i];
					if ( any == 0 )
					{
						var rb = rs0 >> 4; rs0 = Lcg( rs0 );
						for ( var i = 0; i < 4; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 8; }
						rb = rs1 >> 4; rs1 = Lcg( rs1 );
						for ( var i = 4; i < 8; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 8; }
						rb = rs2 >> 4; rs2 = Lcg( rs2 );
						for ( var i = 8; i < 12; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 8; }
						rb = rs3 >> 4; rs3 = Lcg( rs3 );
						for ( var i = 12; i < 16; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 8; }
					}
					cb += 16;
				}

				// Dequantize long block
				cb = 0;
				j = 0;
				while ( j < info.NumSubbands && info.NumCoeffsForBand[j] < 16 )
				{
					var count = info.NumCoeffsForBand[j];
					var sum = 1e-20f;
					for ( var i = 0; i < count; i++ ) { var v = (float)qc[cb + i]; sum += v * v; }
					var scale = _subbandEnergy[j] / MathF.Sqrt( sum );
					for ( var i = 0; i < count; i++ ) coeffs[cb + i] = qc[cb + i] * scale;
					cb += count;
					j++;
				}
				for ( ; j < info.NumSubbands; j++ )
				{
					var sum = 1e-20f;
					for ( var i = 0; i < 16; i++ ) { var v = (float)qc[cb + i]; sum += v * v; }
					var scale = _subbandEnergy[j] / MathF.Sqrt( sum );
					for ( var i = 0; i < 16; i++ ) coeffs[cb + i] = qc[cb + i] * scale;
					cb += 16;
				}
				for ( var i = cb; i < LongBlockLen; i++ ) coeffs[i] = 0f;
			}
			else
			{
				// Randomize short block
				var rb = randval >> 10;
				randval = Lcg( randval );
				for ( var j = 0; j < 4; j++ )
				{
					if ( qc[j] == 0 ) qc[j] = RandomTable[rb & 1];
					rb >>= 4;
				}
				for ( var j = 4; j < 8; j++ )
				{
					var idx = j * 2 - 4;
					if ( ((byte)qc[idx] | (byte)qc[idx + 1]) == 0 )
					{
						rb = randval >> 20; randval = Lcg( randval );
						qc[idx] = RandomTable[rb & 15];
						qc[idx + 1] = RandomTable[(rb >> 4) & 15];
					}
				}
				for ( var j = 8; j < 13; j++ )
				{
					var idx = j * 4 - 20;
					if ( ((byte)qc[idx] | (byte)qc[idx + 1] | (byte)qc[idx + 2] | (byte)qc[idx + 3]) == 0 )
					{
						rb = randval; randval = Lcg( randval );
						qc[idx] = RandomTable[(rb >> 12) & 15];
						qc[idx + 1] = RandomTable[(rb >> 16) & 15];
						qc[idx + 2] = RandomTable[(rb >> 20) & 15];
						qc[idx + 3] = RandomTable[(rb >> 24) & 15];
					}
				}
				var cb = 4 + 8 + 20;
				for ( var j = 13; j < info.NumBands; j++ )
				{
					var num = info.NumCoeffsForBand[j];
					var any = 0;
					for ( var i = 0; i < num; i++ ) any |= (byte)qc[cb + i];
					if ( any == 0 )
					{
						var i = 0;
						for ( ; i + 7 < num; i += 8 )
						{
							rb = randval; randval = Lcg( randval );
							for ( var k = 0; k < 8; k++ ) { qc[cb + i + k] = RandomTable[rb & 15]; rb >>= 4; }
						}
						rb = randval; randval = Lcg( randval );
						for ( ; i < num; i++ ) { qc[cb + i] = RandomTable[rb & 15]; rb >>= 4; }
					}
					cb += num;
				}

				// Dequantize short block
				for ( var j = 0; j < 4; j++ )
					coeffs[j] = qc[j] * _bandEnergy[j];
				for ( var j = 0; j < 4; j++ )
				{
					float x = qc[4 + j * 2], y = qc[4 + j * 2 + 1];
					var scale = _bandEnergy[4 + j] / MathF.Sqrt( x * x + y * y + 1e-20f );
					coeffs[4 + j * 2] = x * scale;
					coeffs[4 + j * 2 + 1] = y * scale;
				}
				cb = 12;
				for ( var j = 8; j < 12; j++ )
				{
					var sum = 1e-20f;
					for ( var i = 0; i < 4; i++ ) { float v = qc[cb + i]; sum += v * v; }
					var scale = _bandEnergy[j] / MathF.Sqrt( sum );
					for ( var i = 0; i < 4; i++ ) coeffs[cb + i] = qc[cb + i] * scale;
					cb += 4;
				}
				for ( var j = 12; j < info.NumBands; j++ )
				{
					var count = info.NumCoeffsForBand[j];
					var sum = 1e-20f;
					for ( var i = 0; i < count; i++ ) { float v = qc[cb + i]; sum += v * v; }
					var scale = _bandEnergy[j] / MathF.Sqrt( sum );
					for ( var i = 0; i < count; i++ ) coeffs[cb + i] = qc[cb + i] * scale;
					cb += count;
				}
				for ( var i = cb; i < ShortBlockLen; i++ ) coeffs[i] = 0f;
			}
		}

		private static void ComputeWindowedSum( float[] output, int outOff, int n, float[] fwd, int fwdOff, short[] rev, int revOff, float revScale, float[] window )
		{
			var n2 = n >> 1;
			for ( var j = 0; j < n2; j++ )
				output[outOff + j] = revScale * rev[revOff + j] * window[n - 1 - j] - fwd[fwdOff + n2 - 1 - j] * window[j];
			for ( var j = 0; j < n2; j++ )
				output[outOff + j + n2] = revScale * rev[revOff + n2 - 1 - j] * window[n2 - 1 - j] + fwd[fwdOff + j] * window[n2 + j];
		}

		private static float SaveOverlappingSamples( short[] buffer, float[] data, int dataOff, int num )
		{
			var half = num / 2;
			var largest = 1.0f;
			for ( var i = 0; i < half; i++ )
			{
				var a = MathF.Abs( data[dataOff + i] );
				if ( a > largest ) largest = a;
			}
			var scale = 32767.0f / largest;
			for ( var i = 0; i < half; i++ )
				buffer[i] = (short)Math.Clamp( (int)MathF.Round( data[dataOff + i] * scale ), short.MinValue, short.MaxValue );
			return 1.0f / scale;
		}

		private int DecodeChannelAfterImdct( int data2Off, int channel, float[] output )
		{
			var isShort = _currentBlockShort;
			var info = _info[isShort ? 1 : 0];
			var resultLength = 0;

			if ( !_postSeek )
			{
				if ( _currentBlockShort == _lastBlockShort )
				{
					var window = isShort ? WindowShort : WindowLong;
					var len = isShort ? ShortBlockLen : LongBlockLen;
					ComputeWindowedSum( output, 0, len, _rawdata, 0, _prevRight[channel], 0, _restoreScale[channel], window );
					resultLength = len;
				}
				else if ( isShort )
				{
					const int len = LongBlockLen / 2 - ShortBlockLen / 2;
					var scale = _restoreScale[channel];
					var prev = _prevRight[channel];
					for ( var i = 0; i < len; i++ ) output[i] = prev[i] * scale;
					ComputeWindowedSum( output, len, ShortBlockLen, _rawdata, 0, prev, len, scale, WindowShort );
					resultLength = LongBlockLen / 2 + ShortBlockLen / 2;
				}
				else
				{
					const int n = ShortBlockLen;
					const int offset = LongBlockLen / 2 - ShortBlockLen / 2;
					ComputeWindowedSum( output, 0, n, _rawdata, 0, _prevRight[channel], 0, _restoreScale[channel], WindowShort );
					var copyLen = LongBlockLen - (offset + n);
					Array.Copy( _rawdata, n / 2, output, n, copyLen );
					resultLength = ShortBlockLen / 2 + LongBlockLen / 2;
				}
			}

			_restoreScale[channel] = SaveOverlappingSamples( _prevRight[channel], _rawdata, data2Off, info.NumCoeffs );
			return resultLength;
		}

		public int DecodeChunk( ReadOnlySpan<byte> mem, out int consumed, float[] out0, float[] out1 )
		{
			consumed = 0;
			if ( _atEof ) return -1;
			if ( mem.Length < 4 ) return -2;

			var skip = 0;
			var offset = DecodeBlockHeader( mem, out var header );
			if ( offset == -4 )
			{
				if ( mem.Length < StreamHeaderSize ) return -2;
				_postSeek = true;
				_blockNumber = 0;
				skip = StreamHeaderSize;
				mem = mem[StreamHeaderSize..];
				offset = DecodeBlockHeader( mem, out header );
				if ( offset == -4 ) return -3;
			}
			if ( offset < 0 ) return offset;

			var blockLen = (int)header.BlockBytes + offset;
			if ( blockLen > MaxEncodedBlockBytes ) return -3;

			var midSideBandLen = header.MidSideBands ? 1 : 0; // (24 / 3 + 7) / 8 == 1
			if ( offset + midSideBandLen + (int)header.Vbstream0Length > blockLen ) return -3;
			if ( header.FinalBlock && header.FinalSamplesDiscard > ShortBlockLen ) return -3;
			if ( header.NumRunlengthArray > (uint)(2 * (header.ThisBlockShort ? ShortBlockLen + 1 : LongBlockLen + 1)) ) return -3;
			if ( blockLen > mem.Length ) return -2;

			if ( header.FinalBlock ) _atEof = true;

			var isShort = header.ThisBlockShort;
			_currentBlockShort = isShort;
			var bi = _info[isShort ? 1 : 0];
			var numCh = header.NumChannelsEncoded;
			var nzMode = header.NonzeroBitarrayMode;

			var postHeader = offset + midSideBandLen;
			var vbstream2 = postHeader + (int)header.Vbstream0Length;
			var packetEnd = blockLen;

			var error = false;
			var s0 = new BitStream { Base = postHeader, End = packetEnd, TotalBits = (uint)((packetEnd - postHeader) * 8) };
			var s1 = new BitStream { Base = packetEnd, End = postHeader, TotalBits = 0 };
			var s2 = new BitStream { Base = vbstream2, End = packetEnd, TotalBits = (uint)((packetEnd - vbstream2) * 8) };

			uint midsideBands = 0;
			if ( header.MidSideEncoded )
			{
				midsideBands = 0xFFFFFFFFu;
			}
			else if ( header.MidSideBands )
			{
				var triples = mem[offset];
				for ( int j = 0, k = 0; j < bi.NumBands; j += 3, k++ )
					if ( (triples & (1 << k)) != 0 )
						midsideBands |= 7u << j;
			}

			// 1. Band exponents
			if ( header.PredictStereoExponent && numCh == 2 )
			{
				DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_band_exponent_correct_huff, _bandExponents, 0, bi.NumBands, ref error );
				DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_band_exponent_stereo_correct_huff, _bandExponents, 32, bi.NumBands, ref error );
			}
			else
			{
				DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_band_exponent_correct_huff, _bandExponents, 0, bi.NumBands * numCh, ref error );
			}
			if ( error ) return -3;

			var curExp = 0;
			for ( var c = 0; c < (header.PredictStereoExponent ? 1 : numCh); c++ )
			{
				var lastv = 0;
				for ( var j = 0; j < bi.NumBands; j++ )
				{
					lastv += (sbyte)_bandExponents[curExp++];
					_bd[c].BandExponent[j] = lastv;
				}
			}
			if ( header.PredictStereoExponent && numCh == 2 )
			{
				for ( var j = 0; j < bi.NumBands; j++ )
					_bd[1].BandExponent[j] = _bd[0].BandExponent[j] + (sbyte)_bandExponents[32 + j];
			}

			// 2. Fine energy mantissas
			for ( var c = 0; c < numCh; c++ )
				ComputeMantissaBitcount( isShort ? 1 : 0, _bd[c].BandExponent, _bd[c].BandMantissaBitcount );

			var slot = 0;
			for ( var c = 0; c < numCh; c++ )
			{
				for ( var j = 0; j < bi.NumBands; j++ )
				{
					var sz = _bd[c].BandMantissaBitcount[j];
					var m = (ushort)ReadVbBits( mem, ref s2, sz, ref error );
					_mantissa[slot++] = (ushort)(m << (MaxFineEnergyBits - sz));
				}
			}
			if ( error ) return -3;

			// 3. Subband values (long blocks)
			int numSubVal = 0, numSubCorr = 0, numSubStereo = 0;
			for ( var j = 0; j < bi.NumBands; j++ )
			{
				var numsub = bi.NumSubbandsForBand[j];
				if ( numsub <= 1 ) continue;
				for ( var c = 0; c < numCh; c++ )
				{
					if ( _bd[c].BandExponent[j] == BandExponentNone ) continue;
					if ( c == 1 && header.PredictStereoSubband )
						numSubStereo += numsub;
					else
					{
						var n = numsub;
						if ( !header.DisableFinalSubbandPredict ) { n--; numSubCorr++; }
						numSubVal += n;
					}
				}
			}

			if ( !isShort )
			{
				DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_subband_value_huff, _subbandValue, 0, numSubVal, ref error );
				if ( !header.DisableFinalSubbandPredict )
					DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_subband_value_last_in_band_correct_huff, _subbandCorrection, 0, numSubCorr, ref error );
				if ( header.PredictStereoSubband )
					DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_subband_value_stereo_correct_huff, _subbandStereoCorrect, 0, numSubStereo, ref error );
			}
			if ( error ) return -3;

			var numRunlen = (int)header.NumRunlengthArray;
			if ( numRunlen > 2050 ) return -3;

			// 4. Nonzero bitflags
			if ( !isShort && nzMode != 3 )
			{
				var bdesc = _nzDesc[nzMode];
				var p = 0;
				for ( var i = 0; i < NumNzHuff; i++ )
				{
					var q = bdesc.NumChunksPerHuff[i];
					if ( q > 0 )
					{
						DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_nonzero_bitflags_huff[i], _huffbits, p, q * 8 * numCh, ref error );
						p += q * 8 * numCh;
					}
				}
				if ( error ) return -3;

				var j = 0;
				var sIdx = numCh - 1;
				for ( var c = 0; c < numCh; c++, sIdx++ )
				{
					for ( var i = 0; i < bdesc.Num8ByteChunks; i++, j++ )
					{
						var srcOff = bdesc.SourcePos[sIdx, i] * 8;
						var dstOff = j * 8;
						var xorByte = bdesc.InvertChunk[i] != 0 ? (byte)0xFF : (byte)0x00;
						for ( var b = 0; b < 8; b++ )
							_nonzeroFlagbits[dstOff + b] = (byte)(_huffbits[srcOff + b] ^ xorByte);
					}
				}
			}

			// 5. Runlength data
			DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_zero_runlength_huff, _runlengthData, 0, numRunlen, ref error );
			_runlengthData[numRunlen] = EndOfZerorun;
			_runlengthData[numRunlen + 1] = EndOfZerorun;
			if ( error ) return -3;

			var numNzCoeffs = 0;
			for ( var i = 0; i < numRunlen; i++ )
				if ( _runlengthData[i] < MaxRunlen ) numNzCoeffs++;

			if ( !isShort )
			{
				var flagBytes = _nzDesc[nzMode].Num8ByteChunks * 8 * numCh;
				for ( var i = 0; i < flagBytes; i++ )
					numNzCoeffs += BitOperations.PopCount( _nonzeroFlagbits[i] );
			}
			if ( numNzCoeffs > numCh * 1024 ) return -3;

			// 6. Coefficient nibble pairs
			var nzSelector = isShort ? 4 : nzMode;
			var numCoeffPairs = (numNzCoeffs + 1) / 2;
			var tp = _nzSelectors[0, nzSelector];
			DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_nonzero_coefficient_pair_huff[tp], _coeffPairs, 0, numCoeffPairs, ref error );
			for ( var i = 0; i < numCoeffPairs; i++ )
			{
				_nonzeroCoeffs[i * 2] = (sbyte)(_coeffPairs[i] & 15);
				_nonzeroCoeffs[i * 2 + 1] = (sbyte)(_coeffPairs[i] >> 4);
			}

			// 7. Coarse runlength bottom 2 bits
			for ( var i = 0; i < numRunlen; i++ )
			{
				if ( _runlengthData[i] >= CoarseRunlenThreshold && _runlengthData[i] < MaxRunlen )
					_runlengthData[i] = (byte)(_runlengthData[i] + ReadVbBits( mem, ref s2, 2, ref error ));
			}

			// 8. Big coefficients
			var numBig = 0;
			for ( var i = 0; i < numNzCoeffs; i++ )
				if ( _nonzeroCoeffs[i] == 0 ) numBig++;

			var tb = _nzSelectors[1, nzSelector];
			var bigTmp = new byte[numBig];
			DecodeHuffArray( mem, ref s0, ref s1, ref s2, rada_nonzero_coefficient_big_huff[tb], bigTmp, 0, numBig, ref error );
			if ( error ) return -3;

			var bigIdx = 0;
			for ( var i = 0; i < numNzCoeffs; i++ )
			{
				if ( _nonzeroCoeffs[i] == 0 )
				{
					if ( bigIdx >= numBig ) return -3;
					_nonzeroCoeffs[i] = (sbyte)bigTmp[bigIdx++];
				}
				else
				{
					_nonzeroCoeffs[i] = (sbyte)(_nonzeroCoeffs[i] - 8);
				}
			}

			// 9. Reconstruct quantized subbands
			for ( var c = 0; c < numCh; c++ )
				Array.Clear( _bd[c].QuantizedSubbands, 0, bi.NumSubbands );

			int curSubVal = 0, curSubCorr = 0, curSubStereo = 0;
			if ( !isShort )
			{
				for ( var c = 0; c < numCh; c++ )
				{
					for ( var j = 0; j < bi.NumBands; j++ )
					{
						var numCoded = bi.NumSubbandsForBand[j];
						if ( numCoded == 1 ) continue;
						var start = bi.FirstSubbandForBand[j];

						if ( _bd[c].BandExponent[j] == BandExponentNone )
						{
							var def = (ushort)(_subbandPredictedSum[j] / numCoded);
							for ( var i = 0; i < numCoded; i++ )
								_bd[c].QuantizedSubbands[start + i] = def;
						}
						else if ( header.PredictStereoSubband && c == 1 )
						{
							for ( var i = 0; i < numCoded; i++ )
							{
								var pred = _bd[0].QuantizedSubbands[start + i];
								var corr = (sbyte)_subbandStereoCorrect[curSubStereo++];
								_bd[c].QuantizedSubbands[start + i] = (ushort)(pred + corr);
							}
						}
						else
						{
							var predSum = _subbandPredictedSum[j];
							var bias = _subbandBias[j];
							var partial = 0;
							if ( !header.DisableFinalSubbandPredict ) numCoded--;
							for ( var i = 0; i < numCoded; i++ )
							{
								var v = (_subbandValue[curSubVal++] - bias) & 63;
								_bd[c].QuantizedSubbands[start + i] = (ushort)v;
								partial += v;
							}
							if ( !header.DisableFinalSubbandPredict )
							{
								var actual = predSum + (sbyte)_subbandCorrection[curSubCorr++];
								var v = actual - partial;
								if ( v < 0 ) return -3;
								_bd[c].QuantizedSubbands[start + numCoded] = (ushort)v;
							}
						}
					}
				}
			}

			// 10. Distribute coefficients into channel arrays
			int curRunlen = 0, curNz = 0;
			var nzBytesPerCh = _nzDesc[nzMode].Num8ByteChunks * 8;
			for ( var c = 0; c < numCh; c++ )
			{
				if ( !DistributeNonzeroCoeffs( _bd[c].QuantizedCoeff, bi.NumQuantizedCoeffs,
					_runlengthData, ref curRunlen, _nonzeroCoeffs, ref curNz,
					_nonzeroFlagbits, c * nzBytesPerCh, isShort ? 0 : nzBytesPerCh * 8 ) )
					return -3;
			}
			if ( curRunlen > numRunlen + 1 ) return -3;

			// 11. Dequantize, mid-side, IMDCT, overlap-add
			var data2Off = bi.NumCoeffs >> 1;
			int len;

			if ( _numChannels == 1 )
			{
				DecodeChannelBeforeImdct( _bd[0], _blockNumber, 0 );
				ImdctOnlyMiddle( _rawdata, _bd[0].DequantizedCoeff, bi.NumCoeffs );
				len = DecodeChannelAfterImdct( data2Off, 0, out0 );
			}
			else if ( numCh == 1 )
			{
				DecodeChannelBeforeImdct( _bd[0], _blockNumber, 0 );
				ImdctOnlyMiddle( _rawdata, _bd[0].DequantizedCoeff, bi.NumCoeffs );
				DecodeChannelAfterImdct( data2Off, 0, out0 );
				len = DecodeChannelAfterImdct( data2Off, 1, out1 );
			}
			else
			{
				DecodeChannelBeforeImdct( _bd[0], _blockNumber, 0 );
				DecodeChannelBeforeImdct( _bd[1], _blockNumber ^ 0x55555555u, bi.NumBands );

				for ( var j = 0; j < bi.NumBands; j++ )
				{
					if ( (midsideBands & (1u << j)) != 0 )
					{
						var c1 = _bd[0].DequantizedCoeff;
						var c2 = _bd[1].DequantizedCoeff;
						var start = bi.FirstCoeffForBand[j];
						var end = start + bi.NumCoeffsForBand[j];
						for ( var i = start; i < end; i++ )
						{
							var x = c1[i];
							var y = c2[i] * 0.5f;
							c1[i] = x + y;
							c2[i] = x - y;
						}
					}
				}

				ImdctOnlyMiddle( _rawdata, _bd[0].DequantizedCoeff, bi.NumCoeffs );
				DecodeChannelAfterImdct( data2Off, 0, out0 );
				ImdctOnlyMiddle( _rawdata, _bd[1].DequantizedCoeff, bi.NumCoeffs );
				len = DecodeChannelAfterImdct( data2Off, 1, out1 );
			}

			_postSeek = false;
			consumed = blockLen + skip;
			_blockNumber++;
			_lastBlockShort = _currentBlockShort;

			if ( header.FinalBlock )
			{
				if ( header.FinalSamplesDiscard > (uint)len ) return -3;
				return len - (int)header.FinalSamplesDiscard;
			}
			return len;
		}
	}
}
