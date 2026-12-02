// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal static class LzhamDecompress
{
	public static LzhamDecompressStatus DecompressMemory( in LzhamParameters parameters, ReadOnlyMemory<byte> source, Span<byte> destination, out uint adler32 )
	{
		if ( !parameters.Validate( requireUnbuffered: true ) )
		{
			adler32 = 0;
			return LzhamDecompressStatus.InvalidParameter;
		}

		var decompressor = new LzhamDecompressor( parameters );
		return decompressor.Decompress( source, destination, out adler32 );
	}
}

internal sealed class LzhamDecompressor
{
	private readonly LzhamParameters _parameters;
	private readonly LzhamLzBase _lzBase = new();
	private readonly SymbolCodec _codec = new();

	private readonly QuasiAdaptiveHuffmanModel[] _literalTables = new QuasiAdaptiveHuffmanModel[1 << LzhamConstants.NumLitPredBits];
	private readonly QuasiAdaptiveHuffmanModel[] _deltaLiteralTables = new QuasiAdaptiveHuffmanModel[1 << LzhamConstants.NumDeltaLitPredBits];
	private readonly QuasiAdaptiveHuffmanModel _mainTable = new();
	private readonly QuasiAdaptiveHuffmanModel[] _repLenTables = new QuasiAdaptiveHuffmanModel[2];
	private readonly QuasiAdaptiveHuffmanModel[] _largeLenTables = new QuasiAdaptiveHuffmanModel[2];
	private readonly QuasiAdaptiveHuffmanModel _distLsbTable = new();

	private readonly AdaptiveBitModel[] _isMatchModel = new AdaptiveBitModel[LzhamConstants.NumStates * (1 << LzhamConstants.NumIsMatchContextBits)];
	private readonly AdaptiveBitModel[] _isRepModel = new AdaptiveBitModel[LzhamConstants.NumStates];
	private readonly AdaptiveBitModel[] _isRep0Model = new AdaptiveBitModel[LzhamConstants.NumStates];
	private readonly AdaptiveBitModel[] _isRep0SingleByteModel = new AdaptiveBitModel[LzhamConstants.NumStates];
	private readonly AdaptiveBitModel[] _isRep1Model = new AdaptiveBitModel[LzhamConstants.NumStates];
	private readonly AdaptiveBitModel[] _isRep2Model = new AdaptiveBitModel[LzhamConstants.NumStates];

	private bool _symbolTablesInitialized;

	public LzhamDecompressor( in LzhamParameters parameters )
	{
		_parameters = parameters;
		_lzBase.Initialize( parameters.DictionarySizeLog2 );

		for ( int i = 0; i < _literalTables.Length; i++ )
			_literalTables[i] = new QuasiAdaptiveHuffmanModel();
		for ( int i = 0; i < _deltaLiteralTables.Length; i++ )
			_deltaLiteralTables[i] = new QuasiAdaptiveHuffmanModel();
		for ( int i = 0; i < _repLenTables.Length; i++ )
			_repLenTables[i] = new QuasiAdaptiveHuffmanModel();
		for ( int i = 0; i < _largeLenTables.Length; i++ )
			_largeLenTables[i] = new QuasiAdaptiveHuffmanModel();

		for ( int i = 0; i < _isMatchModel.Length; i++ )
			_isMatchModel[i] = new AdaptiveBitModel();
		for ( int i = 0; i < _isRepModel.Length; i++ )
		{
			_isRepModel[i] = new AdaptiveBitModel();
			_isRep0Model[i] = new AdaptiveBitModel();
			_isRep0SingleByteModel[i] = new AdaptiveBitModel();
			_isRep1Model[i] = new AdaptiveBitModel();
			_isRep2Model[i] = new AdaptiveBitModel();
		}
	}

	public LzhamDecompressStatus Decompress( ReadOnlyMemory<byte> source, Span<byte> destination, out uint adler32 )
	{
		adler32 = 0;
		_codec.StartDecoding( source );

		if ( (_parameters.Flags & LzhamDecompressFlags.ReadZlibStream) != 0 )
		{
			var zlibStatus = ReadZlibHeader();
			if ( zlibStatus != LzhamDecompressStatus.NotFinished )
				return zlibStatus;
		}

		var initStatus = InitializeSymbolTables();
		if ( initStatus != LzhamDecompressStatus.NotFinished )
			return initStatus;

		var status = LzhamDecompressStatus.NotFinished;
		int dstOffset = 0;

		while ( status == LzhamDecompressStatus.NotFinished )
		{
			int blockType = (int)_codec.ReadBits( LzhamConstants.BlockHeaderBits );
			switch ( blockType )
			{
				case LzhamConstants.BlockTypeSync:
					status = HandleSyncBlock();
					break;
				case LzhamConstants.BlockTypeComp:
					status = HandleCompressedBlock( destination, ref dstOffset );
					break;
				case LzhamConstants.BlockTypeRaw:
					status = HandleRawBlock( destination, ref dstOffset );
					break;
				case LzhamConstants.BlockTypeEof:
					status = LzhamDecompressStatus.Success;
					break;
				default:
					status = LzhamDecompressStatus.FailedBadCode;
					break;
			}
		}

		if ( status == LzhamDecompressStatus.Success )
		{
			_codec.AlignToByte();
			uint hi = _codec.ReadBits( 16 );
			uint lo = _codec.ReadBits( 16 );
			uint storedAdler = (hi << 16) | lo;

			if ( (_parameters.Flags & LzhamDecompressFlags.ComputeAdler32) != 0 )
			{
				uint computed = LzhamChecksum.Adler32( destination.Slice( 0, dstOffset ) );
				if ( computed != storedAdler )
					return LzhamDecompressStatus.FailedAdler32;

				adler32 = computed;
			}
			else
			{
				adler32 = storedAdler;
			}
		}

		return status;
	}

	private LzhamDecompressStatus ReadZlibHeader()
	{
		byte cmf = (byte)_codec.ReadBits( 8 );
		byte flg = (byte)_codec.ReadBits( 8 );

		int check = ((cmf << 8) + flg) % 31;
		if ( check != 0 || (cmf & 0x0F) != LzhamConstants.ZlibMethodLzham )
			return LzhamDecompressStatus.FailedBadZlibHeader;

		bool hasDict = (flg & 32) != 0;
		if ( hasDict )
		{
			if ( _parameters.SeedBytes.Length == 0 )
				return LzhamDecompressStatus.FailedNeedSeedBytes;

			uint expected = 0;
			for ( int i = 0; i < 4; i++ )
				expected = (expected << 8) | _codec.ReadBits( 8 );

			uint actual = LzhamChecksum.Adler32( _parameters.SeedBytes );
			if ( expected != actual )
				return LzhamDecompressStatus.FailedBadSeedBytes;
		}

		return LzhamDecompressStatus.NotFinished;
	}

	private LzhamDecompressStatus InitializeSymbolTables()
	{
		if ( _symbolTablesInitialized )
		{
			ResetAllTables();
			return LzhamDecompressStatus.NotFinished;
		}

		uint flags = _codec.ReadBits( 2 );
		bool fastUpdating = (flags & 2) != 0;
		bool usePolarCodes = (flags & 1) != 0;

		if ( !_literalTables[0].Initialize( false, 256, fastUpdating, usePolarCodes ) )
			return LzhamDecompressStatus.FailedInitializing;

		for ( int i = 1; i < _literalTables.Length; i++ )
			_literalTables[i].CopyFrom( _literalTables[0] );

		if ( !_deltaLiteralTables[0].Initialize( false, 256, fastUpdating, usePolarCodes ) )
			return LzhamDecompressStatus.FailedInitializing;
		for ( int i = 1; i < _deltaLiteralTables.Length; i++ )
			_deltaLiteralTables[i].CopyFrom( _deltaLiteralTables[0] );

		int mainSyms = LzhamConstants.LzxNumSpecialLengths + (int)(_lzBase.NumLzxSlots - LzhamConstants.LzxLowestUsableMatchSlot) * 8;
		if ( !_mainTable.Initialize( false, mainSyms, fastUpdating, usePolarCodes ) )
			return LzhamDecompressStatus.FailedInitializing;

		int repLenSyms = LzhamConstants.NumHugeMatchCodes + (int)(LzhamConstants.MaxMatchLen - LzhamConstants.MinMatchLen + 1);
		int largeLenSyms = LzhamConstants.NumHugeMatchCodes + LzhamConstants.LzxNumSecondaryLengths;

		for ( int i = 0; i < 2; i++ )
		{
			if ( !_repLenTables[i].Initialize( false, repLenSyms, fastUpdating, usePolarCodes ) )
				return LzhamDecompressStatus.FailedInitializing;
			if ( !_largeLenTables[i].Initialize( false, largeLenSyms, fastUpdating, usePolarCodes ) )
				return LzhamDecompressStatus.FailedInitializing;
		}

		if ( !_distLsbTable.Initialize( false, 16, fastUpdating, usePolarCodes ) )
			return LzhamDecompressStatus.FailedInitializing;

		ResetBitModels();

		_symbolTablesInitialized = true;
		return LzhamDecompressStatus.NotFinished;
	}

	private void ResetAllTables()
	{
		foreach ( var table in _literalTables )
			table.Reset();
		foreach ( var table in _deltaLiteralTables )
			table.Reset();
		_mainTable.Reset();
		foreach ( var table in _repLenTables )
			table.Reset();
		foreach ( var table in _largeLenTables )
			table.Reset();
		_distLsbTable.Reset();
		ResetBitModels();
	}

	private void ResetBitModels()
	{
		foreach ( var model in _isMatchModel )
			model.Clear();
		for ( int i = 0; i < _isRepModel.Length; i++ )
		{
			_isRepModel[i].Clear();
			_isRep0Model[i].Clear();
			_isRep0SingleByteModel[i].Clear();
			_isRep1Model[i].Clear();
			_isRep2Model[i].Clear();
		}
	}

	private void ResetHuffmanUpdateRates()
	{
		foreach ( var table in _literalTables )
			table.ResetUpdateRate();
		foreach ( var table in _deltaLiteralTables )
			table.ResetUpdateRate();
		_mainTable.ResetUpdateRate();
		foreach ( var table in _repLenTables )
			table.ResetUpdateRate();
		foreach ( var table in _largeLenTables )
			table.ResetUpdateRate();
		_distLsbTable.ResetUpdateRate();
	}

	private LzhamDecompressStatus HandleSyncBlock()
	{
		uint flushType = _codec.ReadBits( LzhamConstants.BlockFlushTypeBits );
		if ( flushType == 1 )
		{
			ResetHuffmanUpdateRates();
		}
		else if ( flushType == 2 )
		{
			ResetAllTables();
		}

		_codec.AlignToByte();

		uint n0 = _codec.ReadBits( 16 );
		uint n1 = _codec.ReadBits( 16 );
		if ( n0 != 0 || n1 != 0xFFFF )
			return LzhamDecompressStatus.FailedBadSyncBlock;

		return LzhamDecompressStatus.NotFinished;
	}

	private LzhamDecompressStatus HandleRawBlock( Span<byte> destination, ref int dstOffset )
	{
		uint remaining = _codec.ReadBits( 24 );
		uint check = _codec.ReadBits( 8 );

		uint b0 = remaining & 0xFF;
		uint b1 = (remaining >> 8) & 0xFF;
		uint b2 = (remaining >> 16) & 0xFF;

		if ( check != ((b0 ^ b1) ^ b2) )
			return LzhamDecompressStatus.FailedBadRawBlock;

		remaining++; // Account for +1 as in native implementation.

		_codec.AlignToByte();

		while ( remaining > 0 )
		{
			int buffered = _codec.RemoveByteFromBitBuffer();
			if ( buffered < 0 )
				break;

			if ( !TryWriteLiteral( destination, ref dstOffset, (byte)buffered, out var status ) )
				return status;
			remaining--;
		}

		while ( remaining > 0 )
		{
			if ( !TryWriteLiteral( destination, ref dstOffset, (byte)_codec.ReadBits( 8 ), out var status ) )
				return status;
			remaining--;
		}

		return LzhamDecompressStatus.NotFinished;
	}

	private static bool TryWriteLiteral( Span<byte> destination, ref int dstOffset, byte value, out LzhamDecompressStatus status )
	{
		if ( dstOffset >= destination.Length )
		{
			status = LzhamDecompressStatus.FailedDestBufTooSmall;
			return false;
		}

		destination[dstOffset++] = value;
		status = LzhamDecompressStatus.NotFinished;
		return true;
	}

	private LzhamDecompressStatus HandleCompressedBlock( Span<byte> destination, ref int dstOffset )
	{
		_codec.StartArithmeticDecoding();

		int matchHist0 = 1;
		int matchHist1 = 1;
		int matchHist2 = 1;
		int matchHist3 = 1;
		int curState = 0;

		byte prevChar = 0;
		byte prevPrevChar = 0;

		uint blockFlushType = _codec.ReadBits( LzhamConstants.BlockFlushTypeBits );
		if ( blockFlushType == 1 )
		{
			ResetHuffmanUpdateRates();
		}
		else if ( blockFlushType == 2 )
		{
			ResetAllTables();
		}

		bool blockDone = false;

		while ( !blockDone )
		{
			uint literalContext = (uint)(prevChar >> (8 - LzhamConstants.NumIsMatchContextBits));
			uint matchModelIndex = literalContext + (uint)(curState << LzhamConstants.NumIsMatchContextBits);
			uint isMatch = _codec.DecodeBit( _isMatchModel[matchModelIndex] );

			if ( isMatch == 0 )
			{
				var literalStatus = DecodeLiteral( destination, ref dstOffset, ref prevChar, ref prevPrevChar, curState, matchHist0 );
				if ( literalStatus != LzhamDecompressStatus.NotFinished )
					return literalStatus;

				curState = LzhamConstants.LiteralNextState[curState];
				continue;
			}

			int matchLen = 1;
			bool useSecondTable = curState >= LzhamConstants.NumLitStates;

			if ( _codec.DecodeBit( _isRepModel[curState] ) == 1 )
			{
				if ( _codec.DecodeBit( _isRep0Model[curState] ) == 1 )
				{
					if ( _codec.DecodeBit( _isRep0SingleByteModel[curState] ) == 1 )
					{
						matchLen = 1;
						curState = (curState < LzhamConstants.NumLitStates) ? 9 : 11;
					}
					else
					{
						matchLen = DecodeRepLength( useSecondTable );
						curState = (curState < LzhamConstants.NumLitStates) ? 8 : 11;
					}
				}
				else
				{
					matchLen = DecodeRepLength( useSecondTable );

					if ( _codec.DecodeBit( _isRep1Model[curState] ) == 1 )
					{
						(matchHist0, matchHist1) = (matchHist1, matchHist0);
					}
					else if ( _codec.DecodeBit( _isRep2Model[curState] ) == 1 )
					{
						int temp = matchHist2;
						matchHist2 = matchHist1;
						matchHist1 = matchHist0;
						matchHist0 = temp;
					}
					else
					{
						int temp = matchHist3;
						matchHist3 = matchHist2;
						matchHist2 = matchHist1;
						matchHist1 = matchHist0;
						matchHist0 = temp;
					}

					curState = (curState < LzhamConstants.NumLitStates) ? 8 : 11;
				}
			}
			else
			{
				int sym = _codec.Decode( _mainTable );
				if ( sym < LzhamConstants.LzxNumSpecialLengths )
				{
					if ( sym == LzhamConstants.LzxSpecialCodeEndOfBlock )
					{
						blockDone = true;
						continue;
					}

					matchHist0 = matchHist1 = matchHist2 = matchHist3 = 1;
					curState = 0;
					continue;
				}

				sym -= LzhamConstants.LzxNumSpecialLengths;
				matchLen = (sym & 7) + 2;
				int matchSlot = (sym >> 3) + LzhamConstants.LzxLowestUsableMatchSlot;

				if ( matchLen == 9 )
				{
					matchLen = DecodeLargeMatchLength( useSecondTable );
				}

				int numExtraBits = _lzBase.PositionExtraBits[matchSlot];
				int extraBits = 0;

				if ( numExtraBits < 3 )
				{
					if ( numExtraBits > 0 )
						extraBits = (int)_codec.ReadBits( numExtraBits );
				}
				else
				{
					if ( numExtraBits > 4 )
					{
						extraBits = (int)_codec.ReadBits( numExtraBits - 4 );
						extraBits <<= 4;
					}

					int lsb = _codec.Decode( _distLsbTable );
					extraBits += lsb;
				}

				matchHist3 = matchHist2;
				matchHist2 = matchHist1;
				matchHist1 = matchHist0;
				matchHist0 = (int)_lzBase.PositionBase[matchSlot] + extraBits;

				curState = (curState < LzhamConstants.NumLitStates) ? LzhamConstants.NumLitStates : LzhamConstants.NumLitStates + 3;
			}

			var matchStatus = CopyMatch( destination, ref dstOffset, matchHist0, matchLen, ref prevChar, ref prevPrevChar );
			if ( matchStatus != LzhamDecompressStatus.NotFinished )
				return matchStatus;
		}

		_codec.AlignToByte();
		return LzhamDecompressStatus.NotFinished;
	}

	private LzhamDecompressStatus DecodeLiteral( Span<byte> destination, ref int dstOffset, ref byte prevChar, ref byte prevPrevChar, int curState, int matchHist0 )
	{
		int predictorHalf = LzhamConstants.NumLitPredBits / 2;
		byte literal;

		if ( curState < LzhamConstants.NumLitStates )
		{
			int litPred = (prevChar >> (8 - predictorHalf)) | (prevPrevChar >> (8 - predictorHalf)) << predictorHalf;
			int sym = _codec.Decode( _literalTables[litPred] );
			literal = (byte)sym;
		}
		else
		{
			// Delta literal path.
			int srcIndex = dstOffset - matchHist0;
			if ( srcIndex < 0 )
				return LzhamDecompressStatus.FailedBadCode;

			byte repLit0 = destination[srcIndex];
			byte repLit1 = srcIndex > 0 ? destination[srcIndex - 1] : (byte)0;

			int deltaHalf = LzhamConstants.NumDeltaLitPredBits / 2;
			int litPred = (repLit0 >> (8 - deltaHalf)) | (repLit1 >> (8 - deltaHalf)) << deltaHalf;
			int sym = _codec.Decode( _deltaLiteralTables[litPred] );
			literal = (byte)(sym ^ repLit0);
		}

		if ( !TryWriteLiteral( destination, ref dstOffset, literal, out var writeStatus ) )
			return writeStatus;

		prevPrevChar = prevChar;
		prevChar = literal;
		return LzhamDecompressStatus.NotFinished;
	}

	private int DecodeRepLength( bool useSecondTable )
	{
		int tableIndex = useSecondTable ? 1 : 0;
		int length = _codec.Decode( _repLenTables[tableIndex] ) + (int)LzhamConstants.MinMatchLen;
		if ( length == LzhamConstants.MaxMatchLen + 1 )
			length = DecodeHugeMatchLength();
		return length;
	}

	private int DecodeLargeMatchLength( bool useSecondTable )
	{
		int tableIndex = useSecondTable ? 1 : 0;
		int length = 9 + _codec.Decode( _largeLenTables[tableIndex] );
		if ( length == LzhamConstants.MaxMatchLen + 1 )
			length = DecodeHugeMatchLength();
		return length;
	}

	private int DecodeHugeMatchLength()
	{
		int slot = 0;
		while ( slot < 3 )
		{
			uint bit = _codec.ReadBits( 1 );
			if ( bit == 0 )
				break;
			slot++;
		}

		int codeBits = LzhamConstants.HugeMatchCodeLength[slot];
		int extra = (int)_codec.ReadBits( codeBits );
		return (int)LzhamConstants.HugeMatchBaseLength[slot] + extra;
	}

	private LzhamDecompressStatus CopyMatch( Span<byte> destination, ref int dstOffset, int distance, int length, ref byte prevChar, ref byte prevPrevChar )
	{
		if ( distance <= 0 || distance > dstOffset )
			return LzhamDecompressStatus.FailedBadCode;

		if ( length <= 0 )
			return LzhamDecompressStatus.FailedBadCode;

		if ( dstOffset + length > destination.Length )
			return LzhamDecompressStatus.FailedDestBufTooSmall;

		int srcIndex = dstOffset - distance;

		for ( int i = 0; i < length; i++ )
		{
			destination[dstOffset + i] = destination[srcIndex + i];
		}

		int newOffset = dstOffset + length;

		if ( length == 1 )
		{
			prevPrevChar = prevChar;
			prevChar = destination[newOffset - 1];
		}
		else
		{
			prevPrevChar = destination[newOffset - 2];
			prevChar = destination[newOffset - 1];
		}

		dstOffset = newOffset;
		return LzhamDecompressStatus.NotFinished;
	}
}
