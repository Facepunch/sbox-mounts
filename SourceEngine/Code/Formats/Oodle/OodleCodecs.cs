using System;
using System.Buffers.Binary;
using System.IO;

namespace Source1.Oodle;

internal static class OodleCodecs
{
	public static void DecodeKraken( OodleDecompressor core, int mode, byte[] input, int src, int srcEnd, byte[] output, int windowStart, int dst, int dstSize )
	{
		if ( mode > 1 || srcEnd - src < 13 )
			throw new InvalidDataException( "Oodle: invalid Kraken sub-block." );

		var offset = dst - windowStart;
		var scratch = new BufPtr( core.Scratch, 0 );
		var dstCur = dst;
		if ( offset == 0 )
		{
			Buffer.BlockCopy( input, src, output, dstCur, 8 );
			dstCur += 8;
			src += 8;
		}

		int flag = input[src];
		if ( (flag & 0x80) != 0 )
			throw new NotSupportedException( "Oodle: Kraken excess bytes mode is not supported." );

		var litStream = scratch;
		src += core.DecodeBytes( ref litStream, new BufPtr( input, src ), srcEnd, out var litSize, dstSize, false, scratch );
		scratch += litSize;

		var cmdStream = scratch;
		src += core.DecodeBytes( ref cmdStream, new BufPtr( input, src ), srcEnd, out var cmdSize, dstSize, false, scratch );
		scratch += cmdSize;

		if ( srcEnd - src < 3 )
			throw new InvalidDataException( "Oodle: truncated Kraken offset stream." );

		var offsScaling = 0;
		BufPtr packedOffsExtra = default;
		BufPtr packedOffs;
		int offsSize;
		if ( (input[src] & 0x80) != 0 )
		{
			offsScaling = input[src++] - 127;
			packedOffs = scratch;
			src += core.DecodeBytes( ref packedOffs, new BufPtr( input, src ), srcEnd, out offsSize, cmdSize, false, scratch );
			scratch += offsSize;
			if ( offsScaling != 1 )
			{
				packedOffsExtra = scratch;
				src += core.DecodeBytes( ref packedOffsExtra, new BufPtr( input, src ), srcEnd, out var extraCount, offsSize, false, scratch );
				if ( extraCount != offsSize )
					throw new InvalidDataException( "Oodle: Kraken scaled offset extra size mismatch." );
				scratch += extraCount;
			}
		}
		else
		{
			packedOffs = scratch;
			src += core.DecodeBytes( ref packedOffs, new BufPtr( input, src ), srcEnd, out offsSize, cmdSize, false, scratch );
			scratch += offsSize;
		}

		var packedLen = scratch;
		src += core.DecodeBytes( ref packedLen, new BufPtr( input, src ), srcEnd, out var lenSize, dstSize >> 2, false, scratch );

		var offsStream = new int[offsSize];
		var lenStream = new int[lenSize];
		core.UnpackOffsets( input, src, srcEnd, packedOffs, packedOffsExtra, offsScaling, packedLen, offsStream, lenStream );

		var dstEnd = dst + dstSize;
		var cmdBuf = cmdStream.Buf;
		var cmdPos = cmdStream.Pos;
		var cmdEnd = cmdPos + cmdSize;
		var litBuf = litStream.Buf;
		var litPos = litStream.Pos;
		var litEnd = litPos + litSize;
		var lenIdx = 0;
		var offsIdx = 0;

		Span<int> recentOffs = stackalloc int[7];
		recentOffs[3] = recentOffs[4] = recentOffs[5] = -8;
		var lastOffset = -8;

		while ( cmdPos < cmdEnd )
		{
			int f = cmdBuf[cmdPos++];
			var litlen = f & 3;
			var offsIndex = f >> 6;
			var matchlen = (f >> 2) & 0xF;
			if ( litlen == 3 )
				litlen = lenStream[lenIdx++];

			recentOffs[6] = offsIdx < offsStream.Length ? offsStream[offsIdx] : 0;
			if ( mode == 0 )
				OodleDecompressor.CopyAdd( output, dstCur, litBuf, litPos, dstCur + lastOffset, litlen );
			else
				Buffer.BlockCopy( litBuf, litPos, output, dstCur, litlen );
			dstCur += litlen;
			litPos += litlen;

			var matchOff = recentOffs[offsIndex + 3];
			for ( var i = offsIndex + 2; i >= offsIndex; i-- )
				recentOffs[i + 1] = recentOffs[i];
			recentOffs[3] = matchOff;
			lastOffset = matchOff;
			if ( offsIndex == 3 )
				offsIdx++;

			var copyFrom = dstCur + matchOff;
			if ( matchlen != 15 )
			{
				OodleDecompressor.RepeatCopy( output, dstCur, output, copyFrom, matchlen + 2 );
				dstCur += matchlen + 2;
			}
			else
			{
				matchlen = 14 + lenStream[lenIdx++];
				OodleDecompressor.RepeatCopy( output, dstCur, output, copyFrom, matchlen );
				dstCur += matchlen;
			}
		}

		if ( offsIdx != offsStream.Length || lenIdx != lenStream.Length )
			throw new InvalidDataException( "Oodle: Kraken trailing offsets or lengths." );
		var finalLen = dstEnd - dstCur;
		if ( finalLen != litEnd - litPos )
			throw new InvalidDataException( "Oodle: Kraken final literal count mismatch." );
		if ( mode == 0 )
			OodleDecompressor.CopyAdd( output, dstCur, litBuf, litPos, dstCur + lastOffset, finalLen );
		else
			Buffer.BlockCopy( litBuf, litPos, output, dstCur, finalLen );
	}

	public static void DecodeMermaid( OodleDecompressor core, int mode, byte[] input, int src, int srcEnd, byte[] output, int windowStart, int dst, int dstSize )
	{
		if ( mode > 1 || srcEnd - src < 10 )
			throw new InvalidDataException( "Oodle: invalid Mermaid sub-block." );

		var offset = dst - windowStart;
		var tmp = new BufPtr( core.Tmp, 0 );
		var scratch = new BufPtr( core.Scratch, 0 );

		if ( offset == 0 )
		{
			Buffer.BlockCopy( input, src, output, dst, 8 );
			src += 8;
		}

		var litStream = tmp;
		src += core.DecodeBytes( ref litStream, new BufPtr( input, src ), srcEnd, out var litSize, dstSize, false, scratch );
		tmp += litSize;

		var cmdStream = tmp;
		src += core.DecodeBytes( ref cmdStream, new BufPtr( input, src ), srcEnd, out var cmdSize, dstSize, false, scratch );
		tmp += cmdSize;

		int cmdStream2Offs;
		if ( dstSize <= 0x10000 )
		{
			cmdStream2Offs = cmdSize;
		}
		else
		{
			cmdStream2Offs = BinaryPrimitives.ReadUInt16LittleEndian( input.AsSpan( src ) );
			src += 2;
		}

		int off16Count = BinaryPrimitives.ReadUInt16LittleEndian( input.AsSpan( src ) );
		src += 2;
		ushort[] off16;
		if ( off16Count == 0xFFFF )
		{
			var hi = tmp;
			src += core.DecodeBytes( ref hi, new BufPtr( input, src ), srcEnd, out var hiCount, dstSize >> 1, false, scratch );
			tmp += hiCount;
			var lo = tmp;
			src += core.DecodeBytes( ref lo, new BufPtr( input, src ), srcEnd, out var loCount, dstSize >> 1, false, scratch );
			tmp += loCount;
			if ( loCount != hiCount )
				throw new InvalidDataException( "Oodle: Mermaid off16 hi/lo mismatch." );
			off16 = new ushort[loCount];
			for ( var i = 0; i < loCount; i++ )
				off16[i] = (ushort)(lo.Buf[lo.Pos + i] + (hi.Buf[hi.Pos + i] << 8));
		}
		else
		{
			off16 = new ushort[off16Count];
			for ( var i = 0; i < off16Count; i++ )
			{
				off16[i] = BinaryPrimitives.ReadUInt16LittleEndian( input.AsSpan( src ) );
				src += 2;
			}
		}

		var farSizes = OodleDecompressor.ReadLe24( input, src );
		src += 3;
		uint[] off32_1 = [], off32_2 = [];
		if ( farSizes != 0 )
		{
			var s1 = farSizes >> 12;
			var s2 = farSizes & 0xFFF;
			if ( s1 == 4095 ) { s1 = BinaryPrimitives.ReadUInt16LittleEndian( input.AsSpan( src ) ); src += 2; }
			if ( s2 == 4095 ) { s2 = BinaryPrimitives.ReadUInt16LittleEndian( input.AsSpan( src ) ); src += 2; }
			off32_1 = DecodeMermaidFarOffsets( input, ref src, srcEnd, s1, offset );
			off32_2 = DecodeMermaidFarOffsets( input, ref src, srcEnd, s2, offset + 0x10000 );
		}

		var lenPos = src;
		var litPos = litStream.Pos;
		var litBuf = litStream.Buf;
		var off16Idx = 0;
		var savedDist = -8;
		var rem = dstSize;
		var curDst = dst;

		for ( var iter = 0; iter < 2 && rem > 0; iter++ )
		{
			var curSize = Math.Min( rem, 0x10000 );
			var off32 = iter == 0 ? off32_1 : off32_2;
			var cmdPos = iter == 0 ? cmdStream.Pos : cmdStream.Pos + cmdStream2Offs;
			var cmdEnd = iter == 0 ? cmdStream.Pos + cmdStream2Offs : cmdStream.Pos + cmdSize;
			var startOff = (offset == 0 && iter == 0) ? 8 : 0;

			var dstBegin = curDst;
			var dstEnd = curDst + curSize;
			var d = curDst + startOff;
			var off32Idx = 0;
			var recentOffs = savedDist;

			while ( cmdPos < cmdEnd )
			{
				int cmd = cmdStream.Buf[cmdPos++];
				if ( cmd >= 24 )
				{
					var litlen = cmd & 7;
					if ( mode == 0 )
						OodleDecompressor.CopyAdd( output, d, litBuf, litPos, d + recentOffs, litlen );
					else
						OodleDecompressor.RepeatCopy( output, d, litBuf, litPos, litlen );
					d += litlen;
					litPos += litlen;
					if ( (cmd >> 7) == 0 )
						recentOffs = -off16[off16Idx++];
					var matchLen = (cmd >> 3) & 0xF;
					OodleDecompressor.RepeatCopy( output, d, output, d + recentOffs, matchLen );
					d += matchLen;
				}
				else if ( cmd > 2 )
				{
					var length = cmd + 5;
					var offsPtr = dstBegin - (int)off32[off32Idx++];
					recentOffs = offsPtr - d;
					OodleDecompressor.RepeatCopy( output, d, output, offsPtr, length );
					d += length;
				}
				else
				{
					int length = input[lenPos];
					if ( length > 251 )
					{
						length += BinaryPrimitives.ReadUInt16LittleEndian( input.AsSpan( lenPos + 1 ) ) * 4;
						lenPos += 2;
					}
					lenPos++;

					if ( cmd == 0 )
					{
						length += 64;
						if ( mode == 0 )
							OodleDecompressor.CopyAdd( output, d, litBuf, litPos, d + recentOffs, length );
						else
							OodleDecompressor.RepeatCopy( output, d, litBuf, litPos, length );
						d += length;
						litPos += length;
					}
					else if ( cmd == 1 )
					{
						length += 91;
						var offsPtr = d - off16[off16Idx++];
						recentOffs = offsPtr - d;
						OodleDecompressor.RepeatCopy( output, d, output, offsPtr, length );
						d += length;
					}
					else
					{
						length += 29;
						var offsPtr = dstBegin - (int)off32[off32Idx++];
						recentOffs = offsPtr - d;
						OodleDecompressor.RepeatCopy( output, d, output, offsPtr, length );
						d += length;
					}
				}
			}

			var tail = dstEnd - d;
			if ( mode == 0 )
				OodleDecompressor.CopyAdd( output, d, litBuf, litPos, d + recentOffs, tail );
			else
				OodleDecompressor.RepeatCopy( output, d, litBuf, litPos, tail );
			litPos += tail;
			savedDist = recentOffs;
			curDst += curSize;
			rem -= curSize;
		}

		if ( lenPos != srcEnd )
			throw new InvalidDataException( "Oodle: Mermaid trailing length stream." );
	}

	private static uint[] DecodeMermaidFarOffsets( byte[] input, ref int src, int srcEnd, int count, int offset )
	{
		var result = new uint[count];
		if ( offset < 0xC00000 - 1 )
		{
			for ( var i = 0; i < count; i++ )
			{
				var off = (uint)OodleDecompressor.ReadLe24( input, src );
				src += 3;
				result[i] = off;
			}
		}
		else
		{
			for ( var i = 0; i < count; i++ )
			{
				var off = (uint)OodleDecompressor.ReadLe24( input, src );
				src += 3;
				if ( off >= 0xC00000 )
					off += (uint)input[src++] << 22;
				result[i] = off;
			}
		}
		return result;
	}

	public static void DecodeLeviathan( OodleDecompressor core, int mode, byte[] input, int src, int srcEnd, byte[] output, int windowStart, int dst, int dstSize )
	{
		if ( mode > 5 || srcEnd - src < 13 )
			throw new InvalidDataException( $"Oodle: invalid Leviathan sub-block (mode={mode})." );

		var offset = dst - windowStart;
		var tmp = new BufPtr( core.Tmp, 0 );
		var scratch = new BufPtr( core.Scratch, 0 );

		if ( offset == 0 )
		{
			Buffer.BlockCopy( input, src, output, dst, 8 );
			src += 8;
		}

		var offsScaling = 0;
		BufPtr packedOffsExtra = default;
		var offsLimit = dstSize / 3;
		BufPtr packedOffs;
		int offsSize;

		if ( (input[src] & 0x80) == 0 )
		{
			packedOffs = tmp;
			src += core.DecodeBytes( ref packedOffs, new BufPtr( input, src ), srcEnd, out offsSize, offsLimit, false, scratch );
			tmp += offsSize;
		}
		else
		{
			offsScaling = input[src++] - 127;
			packedOffs = tmp;
			src += core.DecodeBytes( ref packedOffs, new BufPtr( input, src ), srcEnd, out offsSize, offsLimit, false, scratch );
			tmp += offsSize;
			if ( offsScaling != 1 )
			{
				packedOffsExtra = tmp;
				src += core.DecodeBytes( ref packedOffsExtra, new BufPtr( input, src ), srcEnd, out var extraCount, offsLimit, false, scratch );
				if ( extraCount != offsSize )
					throw new InvalidDataException( "Oodle: Leviathan extra offset size mismatch." );
				tmp += extraCount;
			}
		}

		var packedLen = tmp;
		src += core.DecodeBytes( ref packedLen, new BufPtr( input, src ), srcEnd, out var lenSize, dstSize / 5, false, scratch );
		tmp += lenSize;

		var litStreams = new (BufPtr Ptr, int Size)[16];
		int litTotal;
		if ( mode <= 1 )
		{
			var outPtr = tmp;
			src += core.DecodeBytes( ref outPtr, new BufPtr( input, src ), srcEnd, out litTotal, dstSize, true, scratch );
			litStreams[0] = (outPtr, litTotal);
		}
		else
		{
			var arrayCount = mode == 2 ? 2 : mode == 3 ? 4 : 16;
			src += core.DecodeMultiArray( new BufPtr( input, src ), srcEnd, tmp, core.Tmp.Length, litStreams.AsSpan( 0, arrayCount ), out litTotal, true, scratch );
		}
		tmp += litTotal;

		if ( src >= srcEnd )
			throw new InvalidDataException( "Oodle: truncated Leviathan command stream." );

		var flag = input[src];
		BufPtr cmdStream = default;
		var hasSingleCmd = false;
		var multiCmd = new (BufPtr Ptr, int Size)[8];
		int cmdTotal;
		if ( (flag & 0x80) == 0 )
		{
			cmdStream = tmp;
			src += core.DecodeBytes( ref cmdStream, new BufPtr( input, src ), srcEnd, out cmdTotal, dstSize, true, scratch );
			hasSingleCmd = true;
			tmp += cmdTotal;
		}
		else
		{
			if ( flag != 0x83 )
				throw new InvalidDataException( $"Oodle: unexpected Leviathan multi-cmd flag 0x{flag:X2}." );
			src++;
			src += core.DecodeMultiArray( new BufPtr( input, src ), srcEnd, tmp, core.Tmp.Length, multiCmd, out cmdTotal, true, scratch );
			tmp += cmdTotal;
		}

		var offsStream = new int[offsSize];
		var lenStream = new int[lenSize];
		core.UnpackOffsets( input, src, srcEnd, packedOffs, packedOffsExtra, offsScaling, packedLen, offsStream, lenStream );

		RunLeviathan( mode, output, windowStart, dst, dstSize, offset, offsStream, lenStream, litStreams, hasSingleCmd, cmdStream, multiCmd, cmdTotal );
	}

	private static void RunLeviathan(
		int mode, byte[] output, int windowStart, int dstStart, int dstSize, int startOffset,
		int[] offsStream, int[] lenStream, (BufPtr Ptr, int Size)[] litStreams,
		bool hasSingleCmd, BufPtr singleCmd, (BufPtr Ptr, int Size)[] multiCmd, int cmdTotal )
	{
		var dst = startOffset == 0 ? dstStart + 8 : dstStart;
		var dstEnd = dstStart + dstSize;
		var lenFront = 0;
		var lenBack = lenStream.Length;
		var offsIdx = 0;

		Span<int> recentOffs = stackalloc int[16];
		for ( var i = 8; i <= 14; i++ )
			recentOffs[i] = -8;
		var matchOff = -8;

		// Command stream state (single or 8-way interleaved by dst position relative to windowStart).
		byte[] cmdBuf = hasSingleCmd ? singleCmd.Buf : multiCmd[0].Ptr.Buf;
		var singleCmdPos = singleCmd.Pos;
		var singleCmdEnd = singleCmd.Pos + cmdTotal;
		var cmdLeft = cmdTotal;
		Span<int> multiCmdPos = stackalloc int[8];
		if ( !hasSingleCmd )
		{
			var dstRelStart = dstStart - windowStart;
			for ( var i = 0; i < 8; i++ )
				multiCmdPos[i] = multiCmd[(i - dstRelStart) & 7].Ptr.Pos;
		}

		// Literal stream state per mode.
		var litBuf = litStreams[0].Ptr.Buf;
		var litPos0 = litStreams[0].Ptr.Pos;
		var litPos1 = litStreams[1].Ptr.Pos;
		Span<int> subAndPos = stackalloc int[16];
		Span<int> o1Pos = stackalloc int[16];
		Span<byte> o1Next = stackalloc byte[16];
		var dstRelBase = dstStart - windowStart;
		if ( mode == 3 )
		{
			for ( var i = 0; i < 4; i++ )
				subAndPos[i] = litStreams[(i - dstRelBase) & 3].Ptr.Pos;
		}
		else if ( mode == 5 )
		{
			for ( var i = 0; i < 16; i++ )
				subAndPos[i] = litStreams[(i - dstRelBase) & 15].Ptr.Pos;
		}
		else if ( mode == 4 )
		{
			for ( var i = 0; i < 16; i++ )
			{
				var p = litStreams[i].Ptr.Pos;
				o1Next[i] = p < litBuf.Length ? litBuf[p] : (byte)0;
				o1Pos[i] = p + 1;
			}
		}

		while ( true )
		{
			int cmd;
			if ( hasSingleCmd )
			{
				if ( singleCmdPos >= singleCmdEnd )
					break;
				cmd = cmdBuf[singleCmdPos++];
			}
			else
			{
				if ( cmdLeft == 0 )
					break;
				cmdLeft--;
				var slot = (dst - windowStart) & 7;
				cmd = cmdBuf[multiCmdPos[slot]++];
			}

			var offsIndex = cmd >> 5;
			var matchlen = (cmd & 7) + 2;
			recentOffs[15] = offsIdx < offsStream.Length ? offsStream[offsIdx] : 0;

			// Copy literals according to Leviathan mode.
			var litCmd = (cmd >> 3) & 3;
			switch ( mode )
			{
				case 0: // Sub
				{
					var litlen = litCmd == 3 ? (lenStream[lenFront++] & 0xFFFFFF) : litCmd;
					OodleDecompressor.CopyAdd( output, dst, litBuf, litPos0, dst + matchOff, litlen );
					dst += litlen;
					litPos0 += litlen;
					break;
				}
				case 1: // Raw
				{
					var litlen = litCmd == 3 ? (lenStream[lenFront++] & 0xFFFFFF) : litCmd;
					OodleDecompressor.RepeatCopy( output, dst, litBuf, litPos0, litlen );
					dst += litlen;
					litPos0 += litlen;
					break;
				}
				case 2: // LamSub
				{
					if ( litCmd != 0 )
					{
						var litlen = litCmd == 3 ? (lenStream[lenFront++] & 0xFFFFFF) : litCmd;
						output[dst] = (byte)(litBuf[litPos1++] + output[dst + matchOff]);
						dst++;
						litlen--;
						OodleDecompressor.CopyAdd( output, dst, litBuf, litPos0, dst + matchOff, litlen );
						dst += litlen;
						litPos0 += litlen;
					}
					break;
				}
				case 3: // SubAnd4
				{
					if ( litCmd != 0 )
					{
						var litlen = litCmd == 3 ? (lenStream[lenFront++] & 0xFFFFFF) : litCmd;
						for ( var i = 0; i < litlen; i++ )
						{
							var s = (dst - windowStart) & 3;
							output[dst] = (byte)(litBuf[subAndPos[s]++] + output[dst + matchOff]);
							dst++;
						}
					}
					break;
				}
				case 4: // O1
				{
					if ( litCmd != 0 )
					{
						var litlen = litCmd == 3 ? lenStream[lenFront++] : litCmd;
						var ctx = output[dst - 1];
						for ( var i = 0; i < litlen; i++ )
						{
							var s = ctx >> 4;
							ctx = o1Next[s];
							output[dst++] = ctx;
							var p = o1Pos[s]++;
							o1Next[s] = p < litBuf.Length ? litBuf[p] : (byte)0;
						}
					}
					break;
				}
				case 5: // SubAnd16
				{
					if ( litCmd != 0 )
					{
						var litlen = litCmd == 3 ? (lenStream[lenFront++] & 0xFFFFFF) : litCmd;
						for ( var i = 0; i < litlen; i++ )
						{
							var s = (dst - windowStart) & 15;
							output[dst] = (byte)(litBuf[subAndPos[s]++] + output[dst + matchOff]);
							dst++;
						}
					}
					break;
				}
			}

			matchOff = recentOffs[offsIndex + 8];
			for ( var i = offsIndex + 7; i >= offsIndex; i-- )
				recentOffs[i + 1] = recentOffs[i];
			recentOffs[8] = matchOff;
			if ( offsIndex == 7 )
				offsIdx++;

			var copyFrom = dst + matchOff;
			if ( copyFrom < windowStart )
				throw new InvalidDataException( "Oodle: Leviathan match before window start." );

			if ( matchlen == 9 )
				matchlen = lenStream[--lenBack] + 6;
			OodleDecompressor.RepeatCopy( output, dst, output, copyFrom, matchlen );
			dst += matchlen;
		}

		if ( offsIdx != offsStream.Length || lenFront != lenBack )
			throw new InvalidDataException( $"Oodle: Leviathan stream mismatch (offs {offsIdx}/{offsStream.Length}, len {lenFront}/{lenBack})." );

		var finalLen = dstEnd - dst;
		if ( finalLen < 0 )
			throw new InvalidDataException( "Oodle: Leviathan output overrun." );
		if ( finalLen > 0 )
		{
			switch ( mode )
			{
				case 0:
					OodleDecompressor.CopyAdd( output, dst, litBuf, litPos0, dst + matchOff, finalLen );
					break;
				case 1:
					OodleDecompressor.RepeatCopy( output, dst, litBuf, litPos0, finalLen );
					break;
				case 2:
					output[dst] = (byte)(litBuf[litPos1++] + output[dst + matchOff]);
					dst++;
					OodleDecompressor.CopyAdd( output, dst, litBuf, litPos0, dst + matchOff, finalLen - 1 );
					break;
				case 3:
					for ( var i = 0; i < finalLen; i++ )
					{
						var s = (dst - windowStart) & 3;
						output[dst] = (byte)(litBuf[subAndPos[s]++] + output[dst + matchOff]);
						dst++;
					}
					break;
				case 4:
					var ctx = output[dst - 1];
					for ( var i = 0; i < finalLen; i++ )
					{
						var s = ctx >> 4;
						ctx = o1Next[s];
						output[dst++] = ctx;
						var p = o1Pos[s]++;
						o1Next[s] = p < litBuf.Length ? litBuf[p] : (byte)0;
					}
					break;
				case 5:
					for ( var i = 0; i < finalLen; i++ )
					{
						var s = (dst - windowStart) & 15;
						output[dst] = (byte)(litBuf[subAndPos[s]++] + output[dst + matchOff]);
						dst++;
					}
					break;
			}
		}
	}
}
