// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

[Flags]
internal enum LzhamDecompressFlags : uint
{
	OutputUnbuffered = 1,
	ComputeAdler32 = 2,
	ReadZlibStream = 4
}

internal enum LzhamDecompressStatus
{
	NotFinished = 0,
	HasMoreOutput = 1,
	NeedsMoreInput = 2,
	Success = 3,
	FailedInitializing = 4,
	FailedDestBufTooSmall = 5,
	FailedExpectedMoreRawBytes = 6,
	FailedBadCode = 7,
	FailedAdler32 = 8,
	FailedBadRawBlock = 9,
	FailedBadCompBlockSyncCheck = 10,
	FailedBadZlibHeader = 11,
	FailedNeedSeedBytes = 12,
	FailedBadSeedBytes = 13,
	FailedBadSyncBlock = 14,
	InvalidParameter = 15
}

internal readonly struct LzhamParameters
{
	public LzhamParameters( int dictSizeLog2, LzhamDecompressFlags flags = LzhamDecompressFlags.OutputUnbuffered, ReadOnlySpan<byte> seedBytes = default )
	{
		DictionarySizeLog2 = dictSizeLog2;
		Flags = flags;
		if ( seedBytes.IsEmpty )
		{
			SeedBytes = Array.Empty<byte>();
		}
		else
		{
			SeedBytes = seedBytes.ToArray();
		}
	}

	public int DictionarySizeLog2 { get; }
	public LzhamDecompressFlags Flags { get; }
	public byte[] SeedBytes { get; }

	public bool Validate( bool requireUnbuffered )
	{
		if ( DictionarySizeLog2 < LzhamConstants.MinDictSizeLog2 || DictionarySizeLog2 > LzhamConstants.MaxDictSizeLog2 )
			return false;
		if ( requireUnbuffered && (Flags & LzhamDecompressFlags.OutputUnbuffered) == 0 )
			return false;
		if ( (SeedBytes.Length > 0) && ((Flags & LzhamDecompressFlags.OutputUnbuffered) != 0) )
			return false;
		return true;
	}
}

internal static class LzhamConstants
{
	public const int MinDictSizeLog2 = 15;
	public const int MaxDictSizeLog2 = 29;
	public const int BlockTypeSync = 0;
	public const int BlockTypeComp = 1;
	public const int BlockTypeRaw = 2;
	public const int BlockTypeEof = 3;
	public const int ZlibMethodLzham = 14;
	public const uint Adler32InitialValue = 1;

	public const uint MinMatchLen = 2;
	public const uint MaxMatchLen = 257;
	public const uint MaxHugeMatchLen = 65536;
	public const int MatchHistorySize = 4;
	public const int NumStates = 12;
	public const int NumLitStates = 7;
	public const int NumLitPredBits = 6;
	public const int NumDeltaLitPredBits = 6;
	public const int NumIsMatchContextBits = 6;
	public const int LzxNumSecondaryLengths = 249;
	public const int NumHugeMatchCodes = 1;
	public const int LzxNumSpecialLengths = 2;
	public const int LzxSpecialCodeEndOfBlock = 0;
	public const int LzxSpecialCodePartialStateReset = 1;
	public const int LzxLowestUsableMatchSlot = 1;
	public const int LzxMaxPositionSlots = 128;

	public const int BlockHeaderBits = 2;
	public const int BlockFlushTypeBits = 2;

	public static readonly byte[] LiteralNextState =
	{
		0, 0, 0, 0, 1, 2, 3,
		4, 5, 6, 4, 5,
		7, 7, 7, 7, 7, 7, 7, 10, 10, 10, 10, 10
	};

	public static readonly uint[] HugeMatchBaseLength =
	{
		MaxMatchLen + 1,
		MaxMatchLen + 1 + 256,
		MaxMatchLen + 1 + 256 + 1024,
		MaxMatchLen + 1 + 256 + 1024 + 4096
	};

	public static readonly byte[] HugeMatchCodeLength = { 8, 10, 12, 16 };
}
