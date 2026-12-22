using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace Respawn.Oodle;

internal readonly struct BufPtr
{
	public readonly byte[] Buf;
	public readonly int Pos;

	public BufPtr( byte[] buf, int pos )
	{
		Buf = buf;
		Pos = pos;
	}

	public static BufPtr operator +( BufPtr p, int n ) => new( p.Buf, p.Pos + n );
	public static BufPtr operator -( BufPtr p, int n ) => new( p.Buf, p.Pos - n );
}

/// <summary>
/// Pure-managed Oodle decompressor supporting Kraken, Mermaid/Selkie, and Leviathan streams.
/// </summary>
internal sealed class OodleDecompressor
{
	private const int LargeBlock = 0x40000;
	private const int SmallBlock = 0x4000;

	private enum DecoderType
	{
		Kraken = 0x6,
		Mermaid = 0xA,
		Leviathan = 0xC,
	}

	private readonly byte[] _scratch = new byte[LargeBlock * 2];
	private readonly byte[] _tmp = new byte[LargeBlock * 2];

	/// <summary>Decompresses an Oodle stream of known decompressed length into a new buffer.</summary>
	public static byte[] Decompress( ReadOnlySpan<byte> input, int decompressedSize, int trailingPadding = 0 )
	{
		var output = new byte[decompressedSize + trailingPadding];
		Decompress( input, output, 0, decompressedSize );
		return output;
	}

	/// <summary>Decompresses an Oodle stream into <paramref name="output"/> starting at <paramref name="outputOffset"/>.</summary>
	public static void Decompress( ReadOnlySpan<byte> input, byte[] output, int outputOffset, int decompressedSize )
	{
		if ( decompressedSize == 0 )
			return;
		// Copy input with 16 bytes of zero padding so unaligned lookahead reads never go out of bounds.
		var paddedInput = new byte[input.Length + 16];
		input.CopyTo( paddedInput );
		DecompressPadded( paddedInput, 0, input.Length, output, outputOffset, decompressedSize );
	}

	/// <summary>
	/// Zero-copy overload when <paramref name="paddedInput"/> already has at least 16 bytes of trailing padding
	/// after <paramref name="inputOffset"/> + <paramref name="inputLen"/>. Automatically decodes independent
	/// <c>restartDecoder</c> chunks in parallel across worker threads for large streams.
	/// </summary>
	public static void DecompressPadded( byte[] paddedInput, int inputOffset, int inputLen, byte[] output, int outputOffset, int decompressedSize )
	{
		if ( decompressedSize == 0 )
			return;

		// Multi-threaded decode when the stream is large enough to benefit (>= 2 MB) and has multiple independent reset chunks.
		if ( decompressedSize >= 2 * 1024 * 1024
			&& TryScanIndependentChunks( paddedInput, inputOffset, inputLen, decompressedSize ) is { Count: >= 2 } chunks )
		{
			var nextIdx = -1;
			Exception error = null;
			var workerCount = Math.Min( chunks.Count, 16 );
			var tasks = new Task[workerCount];
			for ( var w = 0; w < workerCount; w++ )
			{
				tasks[w] = GameTask.RunInThreadAsync( () =>
				{
					var worker = new OodleDecompressor();
					while ( true )
					{
						var ci = System.Threading.Interlocked.Increment( ref nextIdx );
						if ( ci >= chunks.Count || System.Threading.Interlocked.CompareExchange( ref error, null, null ) is not null )
							break;
						try
						{
							var c = chunks[ci];
							worker.DecompressCore( paddedInput, c.InStart, c.InEnd, output, outputOffset + c.OutStart, c.OutEnd - c.OutStart );
						}
						catch ( Exception ex )
						{
							System.Threading.Interlocked.CompareExchange( ref error, ex, null );
							break;
						}
					}
				} );
			}
			for ( var w = 0; w < workerCount; w++ )
				tasks[w].GetAwaiter().GetResult();
			if ( error is not null )
				throw error;
			return;
		}

		var decoder = new OodleDecompressor();
		decoder.DecompressCore( paddedInput, inputOffset, inputOffset + inputLen, output, outputOffset, decompressedSize );
	}

	private readonly record struct StreamChunk( int InStart, int InEnd, int OutStart, int OutEnd );

	/// <summary>
	/// Fast O(blocks) header pre-scan partitioning an Oodle stream at <c>restartDecoder</c> boundaries so each chunk
	/// is 100% self-contained with zero dictionary dependency on prior chunks. Returns <c>null</c> to fall back cleanly
	/// to sequential decode if any cross-chunk whole-match or unexpected header is encountered.
	/// </summary>
	private static List<StreamChunk> TryScanIndependentChunks( byte[] input, int inputOffset, int inputLen, int decompressedSize )
	{
		var inPos = inputOffset;
		var inLimit = inputOffset + inputLen;
		var written = 0;
		var chunkInStart = inputOffset;
		var chunkOutStart = 0;
		var chunks = new List<StreamChunk>( 128 );
		var useChecksums = false;
		var uncompressed = false;

		while ( written < decompressedSize )
		{
			if ( (written & 0x3FFFF) == 0 )
			{
				if ( inPos + 2 > inLimit )
					return null;
				var blockHdrPos = inPos;
				var b1 = input[inPos++];
				var b2 = input[inPos++];
				if ( (b1 & 0xF) != 0xC || ((b1 >> 4) & 3) != 0 )
					return null;
				var restartDecoder = ((b1 >> 7) & 1) != 0;
				uncompressed = ((b1 >> 6) & 1) != 0;
				useChecksums = (b2 >> 7) != 0;
				var dt = b2 & 0x7F;
				if ( dt is not (0x6 or 0xA or 0xC) )
					return null;

				if ( written > 0 && restartDecoder )
				{
					chunks.Add( new StreamChunk( chunkInStart, blockHdrPos, chunkOutStart, written ) );
					chunkInStart = blockHdrPos;
					chunkOutStart = written;
				}
			}

			var dstBytesLeft = Math.Min( decompressedSize - written, LargeBlock );
			if ( uncompressed )
			{
				if ( inPos + dstBytesLeft > inLimit )
					return null;
				inPos += dstBytesLeft;
				written += dstBytesLeft;
				continue;
			}

			if ( inPos + 3 > inLimit )
				return null;
			var v = (input[inPos] << 16) | (input[inPos + 1] << 8) | input[inPos + 2];
			inPos += 3;
			var size = v & 0x3FFFF;
			if ( size == 0x3FFFF )
			{
				var kind = v >> 18;
				if ( kind == 1 )
				{
					if ( inPos >= inLimit )
						return null;
					inPos++;
					written += dstBytesLeft;
					continue;
				}
				if ( kind == 0 )
				{
					var dist = ReadWholeMatchDistance( input, ref inPos, inLimit );
					if ( dist <= 0 || dist > written - chunkOutStart )
						return null;
					written += dstBytesLeft;
					continue;
				}
				if ( kind == 2 )
				{
					if ( inPos + dstBytesLeft > inLimit )
						return null;
					inPos += dstBytesLeft;
					written += dstBytesLeft;
					continue;
				}
				return null;
			}

			if ( useChecksums )
				inPos += 3;
			var compressedSize = size + 1;
			if ( inPos + compressedSize > inLimit )
				return null;
			inPos += compressedSize;
			written += dstBytesLeft;
		}

		chunks.Add( new StreamChunk( chunkInStart, inPos, chunkOutStart, written ) );
		return chunks;
	}

	private void DecompressCore( byte[] input, int inPos, int inputEnd, byte[] output, int outputOffset, int decompressedSize )
	{
		var written = 0;
		var outputBase = 0;
		var decoderType = DecoderType.Leviathan;
		var restartDecoder = false;
		var uncompressed = false;
		var useChecksums = false;

		while ( written < decompressedSize )
		{
			if ( (written & 0x3FFFF) == 0 )
			{
				if ( inPos + 2 > inputEnd )
					throw new InvalidDataException( "Oodle: unexpected EOF reading block header." );
				var b1 = input[inPos++];
				var b2 = input[inPos++];
				if ( (b1 & 0xF) != 0xC || ((b1 >> 4) & 3) != 0 )
					throw new InvalidDataException( $"Oodle: invalid block header 0x{b1:X2}{b2:X2} at offset {inPos - 2}." );
				restartDecoder = ((b1 >> 7) & 1) != 0;
				uncompressed = ((b1 >> 6) & 1) != 0;
				useChecksums = (b2 >> 7) != 0;
				decoderType = (b2 & 0x7F) switch
				{
					0x6 => DecoderType.Kraken,
					0xA => DecoderType.Mermaid,
					0xC => DecoderType.Leviathan,
					var other => throw new NotSupportedException( $"Oodle: unsupported decoder type 0x{other:X2}." ),
				};
			}

			if ( written == 0 || restartDecoder )
			{
				outputBase = written;
				restartDecoder = false;
			}

			var dstBytesLeft = Math.Min( decompressedSize - written, LargeBlock );
			if ( uncompressed )
			{
				if ( inPos + dstBytesLeft > inputEnd )
					throw new InvalidDataException( "Oodle: unexpected EOF reading uncompressed block." );
				Buffer.BlockCopy( input, inPos, output, outputOffset + written, dstBytesLeft );
				inPos += dstBytesLeft;
				written += dstBytesLeft;
				continue;
			}

			if ( inPos + 3 > inputEnd )
				throw new InvalidDataException( "Oodle: unexpected EOF reading quantum header." );
			var v = (input[inPos] << 16) | (input[inPos + 1] << 8) | input[inPos + 2];
			inPos += 3;
			var size = v & 0x3FFFF;
			if ( size == 0x3FFFF )
			{
				var kind = v >> 18;
				if ( kind == 1 )
				{
					if ( inPos >= inputEnd )
						throw new InvalidDataException( "Oodle: unexpected EOF reading memset byte." );
					var fill = input[inPos++];
					output.AsSpan( outputOffset + written, dstBytesLeft ).Fill( fill );
					written += dstBytesLeft;
					continue;
				}
				if ( kind == 0 )
				{
					var dist = ReadWholeMatchDistance( input, ref inPos, inputEnd );
					if ( dist <= 0 || dist > written )
						throw new InvalidDataException( $"Oodle: invalid whole match distance {dist}." );
					var dstIdx = outputOffset + written;
					var srcIdx = dstIdx - dist;
					for ( var i = 0; i < dstBytesLeft; i++ )
						output[dstIdx + i] = output[srcIdx + i];
					written += dstBytesLeft;
					continue;
				}
				if ( kind == 2 )
				{
					if ( inPos + dstBytesLeft > inputEnd )
						throw new InvalidDataException( "Oodle: unexpected EOF reading raw quantum." );
					Buffer.BlockCopy( input, inPos, output, outputOffset + written, dstBytesLeft );
					inPos += dstBytesLeft;
					written += dstBytesLeft;
					continue;
				}
				throw new InvalidDataException( $"Oodle: invalid special quantum header 0x{v:X6}." );
			}

			if ( useChecksums )
				inPos += 3;

			var compressedSize = size + 1;
			if ( inPos + compressedSize > inputEnd )
				throw new InvalidDataException( "Oodle: quantum extends past end of input." );

			var bytesRead = DecodeQuantum( input, inPos, compressedSize, output, outputOffset + outputBase, written - outputBase, dstBytesLeft, decoderType );
			if ( bytesRead != compressedSize )
				throw new InvalidDataException( $"Oodle: quantum consumed {bytesRead} of {compressedSize} bytes." );
			inPos += compressedSize;
			written += dstBytesLeft;
		}
	}

	private static int ReadWholeMatchDistance( byte[] input, ref int pos, int len )
	{
		if ( pos + 2 > len )
			throw new InvalidDataException( "Oodle: unexpected EOF in whole match distance." );
		var v = (input[pos] << 8) | input[pos + 1];
		pos += 2;
		if ( v >= 0x8000 )
			return v - 0x8000 + 1;
		var x = 0;
		var shift = 0;
		while ( pos < len )
		{
			var b = input[pos++];
			if ( (b & 0x80) == 0 )
			{
				x += (b + 0x80) << shift;
				shift += 7;
			}
			else
			{
				x += (b - 0x80) << shift;
				return v + 0x8000 + (x << 15) + 1;
			}
		}
		throw new InvalidDataException( "Oodle: unterminated whole match distance." );
	}

	private int DecodeQuantum( byte[] input, int srcStart, int srcLen, byte[] output, int windowStart, int offset, int outLen, DecoderType type )
	{
		var src = srcStart;
		var srcEnd = srcStart + srcLen;
		var dst = windowStart + offset;
		var dstEnd = dst + outLen;

		while ( dst < dstEnd )
		{
			var dstCount = Math.Min( dstEnd - dst, 0x20000 );
			if ( srcEnd - src < 4 )
				throw new InvalidDataException( "Oodle: truncated sub-block header." );
			var chunkHdr = (input[src] << 16) | (input[src + 1] << 8) | input[src + 2];
			int srcUsed;
			if ( (chunkHdr & 0x800000) == 0 )
			{
				var outPtr = new BufPtr( output, dst );
				srcUsed = DecodeBytes( ref outPtr, new BufPtr( input, src ), srcEnd, out var writtenBytes, dstCount, false, new BufPtr( _scratch, 0 ) );
				if ( writtenBytes != dstCount )
					throw new InvalidDataException( $"Oodle: entropy block size mismatch ({writtenBytes} != {dstCount})." );
			}
			else
			{
				src += 3;
				srcUsed = chunkHdr & 0x7FFFF;
				var mode = (chunkHdr >> 19) & 0xF;
				if ( srcUsed > srcEnd - src )
					throw new InvalidDataException( "Oodle: sub-block exceeds quantum." );
				if ( srcUsed < dstCount )
				{
					switch ( type )
					{
						case DecoderType.Kraken:
							OodleCodecs.DecodeKraken( this, mode, input, src, src + srcUsed, output, windowStart, dst, dstCount );
							break;
						case DecoderType.Mermaid:
							OodleCodecs.DecodeMermaid( this, mode, input, src, src + srcUsed, output, windowStart, dst, dstCount );
							break;
						case DecoderType.Leviathan:
							OodleCodecs.DecodeLeviathan( this, mode, input, src, src + srcUsed, output, windowStart, dst, dstCount );
							break;
					}
				}
				else if ( srcUsed > dstCount || mode != 0 )
				{
					throw new InvalidDataException( $"Oodle: invalid uncompressed sub-block (srcUsed={srcUsed}, dstCount={dstCount}, mode={mode})." );
				}
				else
				{
					Buffer.BlockCopy( input, src, output, dst, dstCount );
				}
			}
			src += srcUsed;
			dst += dstCount;
		}
		return src - srcStart;
	}

	internal byte[] Scratch => _scratch;
	internal byte[] Tmp => _tmp;

	internal static int ReadBe24( byte[] buf, int pos ) => (buf[pos] << 16) | (buf[pos + 1] << 8) | buf[pos + 2];
	internal static uint ReadBe32Padded( byte[] buf, int pos )
	{
		if ( pos + 4 <= buf.Length )
			return BinaryPrimitives.ReadUInt32BigEndian( buf.AsSpan( pos ) );
		uint v = 0;
		for ( var i = 0; i < 4; i++ )
			v = (v << 8) | (pos + i < buf.Length ? buf[pos + i] : 0u);
		return v;
	}

	internal static uint ReadLe32Padded( byte[] buf, int pos )
	{
		if ( pos + 4 <= buf.Length )
			return BinaryPrimitives.ReadUInt32LittleEndian( buf.AsSpan( pos ) );
		uint v = 0;
		for ( var i = 0; i < 4 && pos + i < buf.Length; i++ )
			v |= (uint)buf[pos + i] << (i * 8);
		return v;
	}

	internal static int ReadLe24( byte[] buf, int pos ) => buf[pos] | (buf[pos + 1] << 8) | (buf[pos + 2] << 16);

	internal static void RepeatCopy( byte[] dstBuf, int dst, byte[] srcBuf, int src, int count )
	{
		if ( count <= 0 )
			return;
		if ( !ReferenceEquals( dstBuf, srcBuf ) || count <= Math.Abs( dst - src ) )
		{
			Buffer.BlockCopy( srcBuf, src, dstBuf, dst, count );
			return;
		}
		var dist = dst - src;
		if ( dist >= 8 )
		{
			var n = 0;
			while ( n < count )
			{
				var step = Math.Min( 8, count - n );
				Buffer.BlockCopy( dstBuf, src + n, dstBuf, dst + n, step );
				n += step;
			}
		}
		else
		{
			for ( var i = 0; i < count; i++ )
				dstBuf[dst + i] = dstBuf[src + i];
		}
	}

	internal static void CopyAdd( byte[] dstBuf, int dst, byte[] lhsBuf, int lhs, int rhs, int count )
	{
		for ( var i = 0; i < count; i++ )
			dstBuf[dst + i] = (byte)(lhsBuf[lhs + i] + dstBuf[rhs + i]);
	}

	internal void UnpackOffsets(
		byte[] srcBuf, int src, int srcEnd,
		BufPtr packedOffs, BufPtr packedOffsExtra, int multiDistScale,
		BufPtr packedLen, int[] offsStream, int[] lenStream )
	{
		var bitsA = new BitReader( srcBuf, src, srcEnd );
		bitsA.Refill();
		var bitsB = new BitReader( srcBuf, srcEnd, src );
		bitsB.RefillBackwards();

		if ( bitsB.Bits < 0x2000 )
			throw new InvalidDataException( "Oodle: invalid u32 length stream count." );
		var n = bitsB.LeadingZeros();
		bitsB.BitPos += n;
		bitsB.Bits <<= n;
		bitsB.RefillBackwards();
		n++;
		var u32LenStreamSize = (int)((bitsB.Bits >> (32 - n)) - 1);
		bitsB.BitPos += n;
		bitsB.Bits <<= n;
		bitsB.RefillBackwards();

		var poPos = packedOffs.Pos;
		var poBuf = packedOffs.Buf;
		if ( multiDistScale == 0 )
		{
			for ( var i = 0; i < offsStream.Length; i += 2 )
			{
				offsStream[i] = -bitsA.ReadDistance( poBuf[poPos++] );
				if ( i + 1 < offsStream.Length )
					offsStream[i + 1] = -bitsB.ReadDistanceB( poBuf[poPos++] );
			}
		}
		else
		{
			for ( var i = 0; i < offsStream.Length; i += 2 )
			{
				int cmd = poBuf[poPos++];
				if ( (cmd >> 3) > 26 )
					throw new InvalidDataException( "Oodle: invalid scaled offset cmd." );
				var offs = ((8 + (cmd & 7)) << (cmd >> 3)) | bitsA.ReadMoreThan24Bits( cmd >> 3 );
				offsStream[i] = 8 - offs;
				if ( i + 1 < offsStream.Length )
				{
					cmd = poBuf[poPos++];
					if ( (cmd >> 3) > 26 )
						throw new InvalidDataException( "Oodle: invalid scaled offset cmd B." );
					offs = ((8 + (cmd & 7)) << (cmd >> 3)) | bitsB.ReadMoreThan24BitsB( cmd >> 3 );
					offsStream[i + 1] = 8 - offs;
				}
			}
			if ( multiDistScale != 1 )
			{
				var exBuf = packedOffsExtra.Buf;
				var exPos = packedOffsExtra.Pos;
				for ( var i = 0; i < offsStream.Length; i++ )
					offsStream[i] = offsStream[i] * multiDistScale - exBuf[exPos++];
			}
		}

		if ( u32LenStreamSize < 0 || u32LenStreamSize > 512 )
			throw new InvalidDataException( $"Oodle: invalid u32 length stream size {u32LenStreamSize}." );

		Span<uint> u32LenBuf = stackalloc uint[u32LenStreamSize];
		for ( var i = 0; i < u32LenStreamSize; i++ )
			u32LenBuf[i] = (uint)((i & 1) == 0 ? bitsA.ReadLength() : bitsB.ReadLengthB());

		bitsA.Pos -= (24 - bitsA.BitPos) >> 3;
		bitsB.Pos += (24 - bitsB.BitPos) >> 3;
		if ( bitsA.Pos != bitsB.Pos )
			throw new InvalidDataException( $"Oodle: offset bitreaders did not meet ({bitsA.Pos} != {bitsB.Pos})." );

		var u32Idx = 0;
		var plBuf = packedLen.Buf;
		var plPos = packedLen.Pos;
		for ( var i = 0; i < lenStream.Length; i++ )
		{
			uint v = plBuf[plPos++];
			if ( v == 255 )
				v = u32LenBuf[u32Idx++] + 255;
			lenStream[i] = (int)(v + 3);
		}
		if ( u32Idx != u32LenStreamSize )
			throw new InvalidDataException( "Oodle: unused entries in u32 length stream." );
	}

	internal int DecodeBytes( ref BufPtr output, BufPtr src, int srcEnd, out int decodedSize, int outputSize, bool forceMemmove, BufPtr scratch )
	{
		var srcOrg = src.Pos;
		var srcBuf = src.Buf;
		var p = src.Pos;

		if ( srcEnd - p < 2 )
			throw new InvalidDataException( "Oodle: truncated entropy chunk." );

		var chunkType = (srcBuf[p] >> 4) & 7;
		if ( chunkType == 0 )
		{
			int rawSize;
			if ( srcBuf[p] >= 0x80 )
			{
				rawSize = ((srcBuf[p] << 8) | srcBuf[p + 1]) & 0xFFF;
				p += 2;
			}
			else
			{
				if ( srcEnd - p < 3 )
					throw new InvalidDataException( "Oodle: truncated raw header." );
				rawSize = ReadBe24( srcBuf, p );
				if ( (rawSize & ~0x3FFFF) != 0 )
					throw new InvalidDataException( "Oodle: reserved bits set in raw header." );
				p += 3;
			}
			if ( rawSize > outputSize || rawSize > srcEnd - p )
				throw new InvalidDataException( "Oodle: raw chunk out of range." );
			decodedSize = rawSize;
			if ( forceMemmove || !ReferenceEquals( srcBuf, output.Buf ) )
				Buffer.BlockCopy( srcBuf, p, output.Buf, output.Pos, rawSize );
			else
				output = new BufPtr( output.Buf, p );
			return (p + rawSize) - srcOrg;
		}

		int srcSize, dstSize;
		if ( srcBuf[p] >= 0x80 )
		{
			if ( srcEnd - p < 3 )
				throw new InvalidDataException( "Oodle: truncated short entropy header." );
			var bits = ReadBe24( srcBuf, p );
			srcSize = bits & 0x3FF;
			dstSize = srcSize + ((bits >> 10) & 0x3FF) + 1;
			p += 3;
		}
		else
		{
			if ( srcEnd - p < 5 )
				throw new InvalidDataException( "Oodle: truncated long entropy header." );
			var bits = BinaryPrimitives.ReadUInt32BigEndian( srcBuf.AsSpan( p + 1 ) );
			srcSize = (int)(bits & 0x3FFFF);
			dstSize = (int)((((bits >> 18) | ((uint)srcBuf[p] << 14)) & 0x3FFFF) + 1);
			if ( srcSize >= dstSize )
				throw new InvalidDataException( "Oodle: invalid long entropy sizes." );
			p += 5;
		}

		if ( srcSize > srcEnd - p || dstSize > outputSize )
			throw new InvalidDataException( "Oodle: entropy chunk exceeds bounds." );

		var dst = output;
		if ( ReferenceEquals( dst.Buf, _scratch ) )
			scratch = new BufPtr( scratch.Buf, scratch.Pos + dstSize );

		var srcPtr = new BufPtr( srcBuf, p );
		var srcUsed = chunkType switch
		{
			2 or 4 => DecodeBytesHuffman( srcPtr, srcSize, dst, dstSize, chunkType >> 1 ),
			5 => DecodeRecursive( srcPtr, srcSize, dst, dstSize, scratch ),
			3 => DecodeRle( srcPtr, srcSize, dst, dstSize, scratch ),
			1 => DecodeTans( srcPtr, srcSize, dst, dstSize ),
			_ => throw new InvalidDataException( $"Oodle: unknown entropy chunk type {chunkType}." ),
		};

		if ( srcUsed != srcSize )
			throw new InvalidDataException( $"Oodle: entropy type {chunkType} used {srcUsed} of {srcSize} bytes." );
		decodedSize = dstSize;
		return (p + srcSize) - srcOrg;
	}

	private int DecodeBytesHuffman( BufPtr src, int srcSize, BufPtr output, int outputSize, int mode )
	{
		var srcBuf = src.Buf;
		var p = src.Pos;
		var srcEnd = p + srcSize;

		var bits = new BitReader( srcBuf, p, srcEnd );
		bits.Refill();

		var codePrefix = HuffRevLut.BasePrefix.ToArray();
		var syms = new byte[1280];
		int numSyms;
		if ( !bits.ReadBitNoRefill() )
			numSyms = HuffReadCodeLengthsOld( ref bits, syms, codePrefix );
		else if ( !bits.ReadBitNoRefill() )
			numSyms = HuffReadCodeLengthsNew( ref bits, syms, codePrefix );
		else
			throw new InvalidDataException( "Oodle: invalid Huffman code length mode." );

		p = bits.Pos - ((24 - bits.BitPos) / 8);

		if ( numSyms == 1 )
		{
			output.Buf.AsSpan( output.Pos, outputSize ).Fill( syms[0] );
			return srcSize;
		}

		var revLut = HuffRevLut.Make( codePrefix, syms );
		if ( mode == 1 )
		{
			if ( srcEnd - p < 3 )
				throw new InvalidDataException( "Oodle: truncated Huffman 3-stream header." );
			int splitMid = BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( p ) );
			p += 2;
			HuffRevLut.DecodeBytes( srcBuf, p, p + splitMid, srcEnd, output.Buf, output.Pos, output.Pos + outputSize, revLut );
		}
		else
		{
			if ( srcEnd - p < 6 )
				throw new InvalidDataException( "Oodle: truncated Huffman 6-stream header." );
			var halfOutputSize = (outputSize + 1) >> 1;
			var splitMid = ReadLe24( srcBuf, p );
			p += 3;
			if ( splitMid > srcEnd - p )
				throw new InvalidDataException( "Oodle: Huffman 6-stream splitMid out of range." );
			var srcMid = p + splitMid;
			int splitLeft = BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( p ) );
			p += 2;
			if ( splitLeft + 2 > srcEnd - p || srcEnd - srcMid < 3 )
				throw new InvalidDataException( "Oodle: Huffman 6-stream splitLeft out of range." );
			int splitRight = BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( srcMid ) );
			if ( splitRight + 2 > srcEnd - (srcMid + 2) )
				throw new InvalidDataException( "Oodle: Huffman 6-stream splitRight out of range." );

			HuffRevLut.DecodeBytes( srcBuf, p, p + splitLeft, srcMid, output.Buf, output.Pos, output.Pos + halfOutputSize, revLut );
			HuffRevLut.DecodeBytes( srcBuf, srcMid + 2, srcMid + 2 + splitRight, srcEnd, output.Buf, output.Pos + halfOutputSize, output.Pos + outputSize, revLut );
		}
		return srcSize;
	}

	private static int HuffReadCodeLengthsOld( ref BitReader bits, byte[] syms, int[] codePrefix )
	{
		if ( bits.ReadBitNoRefill() )
		{
			var sym = 0;
			var numSymbols = 0;
			var avgBitsX4 = 32;
			var forcedBits = bits.ReadBitsNoRefill( 2 );
			var thres = 1u << (31 - (20 >> forcedBits));
			var skipInitialZeros = bits.ReadBit();

			while ( sym != 256 )
			{
				if ( skipInitialZeros )
				{
					skipInitialZeros = false;
				}
				else
				{
					if ( (bits.Bits & 0xFF000000u) == 0 )
						throw new InvalidDataException( "Oodle: bad zero run in Huffman table." );
					sym += bits.ReadBitsNoRefill( 2 * (bits.LeadingZeros() + 1) ) - 2 + 1;
					if ( sym >= 256 )
						break;
				}
				bits.Refill();
				if ( (bits.Bits & 0xFF000000u) == 0 )
					throw new InvalidDataException( "Oodle: bad symbol count in Huffman table." );
				var n = bits.ReadBitsNoRefill( 2 * (bits.LeadingZeros() + 1) ) - 2 + 1;
				if ( sym + n > 256 )
					throw new InvalidDataException( "Oodle: Huffman symbol count overflow." );
				bits.Refill();
				numSymbols += n;
				do
				{
					if ( bits.Bits < thres )
						throw new InvalidDataException( "Oodle: gamma code too large." );
					var lz = bits.LeadingZeros();
					var v = bits.ReadBitsNoRefill( lz + forcedBits + 1 ) + ((lz - 1) << forcedBits);
					var codelen = (-(v & 1) ^ (v >> 1)) + ((avgBitsX4 + 2) >> 2);
					if ( codelen < 1 || codelen > 11 )
						throw new InvalidDataException( $"Oodle: invalid Huffman code length {codelen}." );
					avgBitsX4 = codelen + ((3 * avgBitsX4 + 2) >> 2);
					bits.Refill();
					syms[codePrefix[codelen]++] = (byte)sym;
					sym++;
					n--;
				} while ( n != 0 );
			}
			if ( sym != 256 || numSymbols < 2 )
				throw new InvalidDataException( "Oodle: malformed old Huffman table." );
			return numSymbols;
		}
		else
		{
			var numSymbols = bits.ReadBitsNoRefill( 8 );
			if ( numSymbols == 0 )
				throw new InvalidDataException( "Oodle: empty sparse Huffman table." );
			if ( numSymbols == 1 )
			{
				syms[0] = (byte)bits.ReadBitsNoRefill( 8 );
			}
			else
			{
				var codelenBits = bits.ReadBitsNoRefill( 3 );
				if ( codelenBits > 4 )
					throw new InvalidDataException( "Oodle: invalid sparse codelenBits." );
				for ( var i = 0; i < numSymbols; i++ )
				{
					bits.Refill();
					var sym = (byte)bits.ReadBitsNoRefill( 8 );
					var codelen = bits.ReadBitsNoRefillZero( codelenBits ) + 1;
					if ( codelen > 11 )
						throw new InvalidDataException( "Oodle: invalid sparse codelen." );
					syms[codePrefix[codelen]++] = sym;
				}
			}
			return numSymbols;
		}
	}

	private static int HuffReadCodeLengthsNew( ref BitReader bits, byte[] syms, int[] codePrefix )
	{
		var forcedBits = bits.ReadBitsNoRefill( 2 );
		var numSymbols = bits.ReadBitsNoRefill( 8 ) + 1;
		var fluff = bits.ReadFluff( numSymbols );

		var codeLen = new byte[512];
		var br2 = new BitReader2
		{
			Buf = bits.Buf,
			Pos = bits.Pos - ((24 - bits.BitPos + 7) >> 3),
			End = bits.End,
			BitPos = (bits.BitPos - 24) & 7,
		};

		DecodeGolombRiceLengths( codeLen.AsSpan( 0, numSymbols + fluff ), ref br2 );
		DecodeGolombRiceBits( codeLen.AsSpan( 0, numSymbols ), forcedBits, ref br2 );

		bits.BitPos = 24;
		bits.Pos = br2.Pos;
		bits.Bits = 0;
		bits.Refill();
		bits.Bits <<= br2.BitPos;
		bits.BitPos += br2.BitPos;

		var runningSum = 0x1E;
		for ( var i = 0; i < numSymbols; i++ )
		{
			int v = codeLen[i];
			v = (~(v & 1) + 1) ^ (v >> 1);
			var len = v + (runningSum >> 2) + 1;
			if ( len < 1 || len > 11 )
				throw new InvalidDataException( $"Oodle: invalid new Huffman code length {len}." );
			codeLen[i] = (byte)len;
			runningSum += v;
		}

		var ranges = ConvertToRanges( numSymbols, fluff, codeLen, ref bits );
		var cp = 0;
		foreach ( var range in ranges )
		{
			var sym = range.Symbol;
			for ( var j = 0; j < range.Num; j++ )
			{
				var l = codeLen[cp + j];
				syms[codePrefix[l]++] = (byte)sym;
				sym++;
			}
			cp += range.Num;
		}
		return numSymbols;
	}

	private static readonly uint[] RiceCodeBits2Value =
	[
		0x80000000, 0x00000007, 0x10000006, 0x00000006, 0x20000005, 0x00000105, 0x10000005, 0x00000005,
		0x30000004, 0x00000204, 0x10000104, 0x00000104, 0x20000004, 0x00010004, 0x10000004, 0x00000004,
		0x40000003, 0x00000303, 0x10000203, 0x00000203, 0x20000103, 0x00010103, 0x10000103, 0x00000103,
		0x30000003, 0x00020003, 0x10010003, 0x00010003, 0x20000003, 0x01000003, 0x10000003, 0x00000003,
		0x50000002, 0x00000402, 0x10000302, 0x00000302, 0x20000202, 0x00010202, 0x10000202, 0x00000202,
		0x30000102, 0x00020102, 0x10010102, 0x00010102, 0x20000102, 0x01000102, 0x10000102, 0x00000102,
		0x40000002, 0x00030002, 0x10020002, 0x00020002, 0x20010002, 0x01010002, 0x10010002, 0x00010002,
		0x30000002, 0x02000002, 0x11000002, 0x01000002, 0x20000002, 0x00000012, 0x10000002, 0x00000002,
		0x60000001, 0x00000501, 0x10000401, 0x00000401, 0x20000301, 0x00010301, 0x10000301, 0x00000301,
		0x30000201, 0x00020201, 0x10010201, 0x00010201, 0x20000201, 0x01000201, 0x10000201, 0x00000201,
		0x40000101, 0x00030101, 0x10020101, 0x00020101, 0x20010101, 0x01010101, 0x10010101, 0x00010101,
		0x30000101, 0x02000101, 0x11000101, 0x01000101, 0x20000101, 0x00000111, 0x10000101, 0x00000101,
		0x50000001, 0x00040001, 0x10030001, 0x00030001, 0x20020001, 0x01020001, 0x10020001, 0x00020001,
		0x30010001, 0x02010001, 0x11010001, 0x01010001, 0x20010001, 0x00010011, 0x10010001, 0x00010001,
		0x40000001, 0x03000001, 0x12000001, 0x02000001, 0x21000001, 0x01000011, 0x11000001, 0x01000001,
		0x30000001, 0x00000021, 0x10000011, 0x00000011, 0x20000001, 0x00001001, 0x10000001, 0x00000001,
		0x70000000, 0x00000600, 0x10000500, 0x00000500, 0x20000400, 0x00010400, 0x10000400, 0x00000400,
		0x30000300, 0x00020300, 0x10010300, 0x00010300, 0x20000300, 0x01000300, 0x10000300, 0x00000300,
		0x40000200, 0x00030200, 0x10020200, 0x00020200, 0x20010200, 0x01010200, 0x10010200, 0x00010200,
		0x30000200, 0x02000200, 0x11000200, 0x01000200, 0x20000200, 0x00000210, 0x10000200, 0x00000200,
		0x50000100, 0x00040100, 0x10030100, 0x00030100, 0x20020100, 0x01020100, 0x10020100, 0x00020100,
		0x30010100, 0x02010100, 0x11010100, 0x01010100, 0x20010100, 0x00010110, 0x10010100, 0x00010100,
		0x40000100, 0x03000100, 0x12000100, 0x02000100, 0x21000100, 0x01000110, 0x11000100, 0x01000100,
		0x30000100, 0x00000120, 0x10000110, 0x00000110, 0x20000100, 0x00001100, 0x10000100, 0x00000100,
		0x60000000, 0x00050000, 0x10040000, 0x00040000, 0x20030000, 0x01030000, 0x10030000, 0x00030000,
		0x30020000, 0x02020000, 0x11020000, 0x01020000, 0x20020000, 0x00020010, 0x10020000, 0x00020000,
		0x40010000, 0x03010000, 0x12010000, 0x02010000, 0x21010000, 0x01010010, 0x11010000, 0x01010000,
		0x30010000, 0x00010020, 0x10010010, 0x00010010, 0x20010000, 0x00011000, 0x10010000, 0x00010000,
		0x50000000, 0x04000000, 0x13000000, 0x03000000, 0x22000000, 0x02000010, 0x12000000, 0x02000000,
		0x31000000, 0x01000020, 0x11000010, 0x01000010, 0x21000000, 0x01001000, 0x11000000, 0x01000000,
		0x40000000, 0x00000030, 0x10000020, 0x00000020, 0x20000010, 0x00001010, 0x10000010, 0x00000010,
		0x30000000, 0x00002000, 0x10001000, 0x00001000, 0x20000000, 0x00100000, 0x10000000, 0x00000000,
	];

	private static readonly byte[] RiceCodeBits2Len =
	[
		0, 1, 1, 2, 1, 2, 2, 3, 1, 2, 2, 3, 2, 3, 3, 4, 1, 2, 2, 3, 2, 3, 3, 4, 2, 3, 3, 4, 3, 4, 4, 5,
		1, 2, 2, 3, 2, 3, 3, 4, 2, 3, 3, 4, 3, 4, 4, 5, 2, 3, 3, 4, 3, 4, 4, 5, 3, 4, 4, 5, 4, 5, 5, 6,
		1, 2, 2, 3, 2, 3, 3, 4, 2, 3, 3, 4, 3, 4, 4, 5, 2, 3, 3, 4, 3, 4, 4, 5, 3, 4, 4, 5, 4, 5, 5, 6,
		2, 3, 3, 4, 3, 4, 4, 5, 3, 4, 4, 5, 4, 5, 5, 6, 3, 4, 4, 5, 4, 5, 5, 6, 4, 5, 5, 6, 5, 6, 6, 7,
		1, 2, 2, 3, 2, 3, 3, 4, 2, 3, 3, 4, 3, 4, 4, 5, 2, 3, 3, 4, 3, 4, 4, 5, 3, 4, 4, 5, 4, 5, 5, 6,
		2, 3, 3, 4, 3, 4, 4, 5, 3, 4, 4, 5, 4, 5, 5, 6, 3, 4, 4, 5, 4, 5, 5, 6, 4, 5, 5, 6, 5, 6, 6, 7,
		2, 3, 3, 4, 3, 4, 4, 5, 3, 4, 4, 5, 4, 5, 5, 6, 3, 4, 4, 5, 4, 5, 5, 6, 4, 5, 5, 6, 5, 6, 6, 7,
		3, 4, 4, 5, 4, 5, 5, 6, 4, 5, 5, 6, 5, 6, 6, 7, 4, 5, 5, 6, 5, 6, 6, 7, 5, 6, 6, 7, 6, 7, 7, 8,
	];

	internal static void DecodeGolombRiceLengths( Span<byte> dst, ref BitReader2 br )
	{
		var p = br.Pos;
		var pEnd = br.End;
		if ( p >= pEnd )
			throw new InvalidDataException( "Oodle: Golomb-Rice EOF." );

		var count = -br.BitPos;
		var v = br.Buf[p++] & (255 >> br.BitPos);
		Span<byte> tmp = stackalloc byte[4];
		while ( true )
		{
			if ( v == 0 )
			{
				count += 8;
			}
			else
			{
				var x = (int)RiceCodeBits2Value[v];
				var len = Math.Min( dst.Length, 4 );
				BinaryPrimitives.WriteInt32LittleEndian( tmp, count + (x & 0x0F0F0F0F) );
				tmp[..len].CopyTo( dst );
				if ( dst.Length > 4 )
				{
					var dst2 = dst[4..];
					var len2 = Math.Min( dst2.Length, 4 );
					BinaryPrimitives.WriteInt32LittleEndian( tmp, (x >> 4) & 0x0F0F0F0F );
					tmp[..len2].CopyTo( dst2 );
				}
				int step = RiceCodeBits2Len[v];
				if ( dst.Length <= step )
				{
					for ( var i = dst.Length; i < step; i++ )
						v &= v - 1;
					break;
				}
				dst = dst[step..];
				count = x >> 28;
			}
			if ( p >= pEnd )
				throw new InvalidDataException( "Oodle: Golomb-Rice EOF in loop." );
			v = br.Buf[p++];
		}

		var bitpos = 0;
		if ( (v & 1) == 0 )
		{
			if ( v == 0 )
				throw new InvalidDataException( "Oodle: invalid Golomb-Rice tail." );
			bitpos = 8 - BitOperations.TrailingZeroCount( (uint)v );
			p--;
		}
		br.Pos = p;
		br.BitPos = bitpos;
	}

	private static void DecodeGolombRiceBits( Span<byte> dst, int bitcount, ref BitReader2 br )
	{
		if ( bitcount == 0 )
			return;
		var p = br.Pos;
		var bitpos = br.BitPos;
		var bitsRequired = bitpos + bitcount * dst.Length;
		var bytesRequired = (bitsRequired + 7) >> 3;
		if ( bytesRequired >= br.End - p )
			throw new InvalidDataException( "Oodle: Golomb-Rice bits overflow." );

		br.Pos = p + (bitsRequired >> 3);
		br.BitPos = bitsRequired & 7;

		Span<byte> bytes = stackalloc byte[8];
		while ( !dst.IsEmpty )
		{
			ulong bits;
			if ( bitcount == 1 )
			{
				bits = (ReadBe32Padded( br.Buf, p ) >> (24 - bitpos)) & 0xFFu;
				p += 1;
				bits = (bits | (bits << 28)) & 0xF0000000FUL;
				bits = (bits | (bits << 14)) & 0x3000300030003UL;
				bits = (bits | (bits << 7)) & 0x0101010101010101UL;
			}
			else if ( bitcount == 2 )
			{
				bits = (ReadBe32Padded( br.Buf, p ) >> (16 - bitpos)) & 0xFFFFu;
				p += 2;
				bits = (bits | (bits << 24)) & 0xFF000000FFUL;
				bits = (bits | (bits << 12)) & 0xF000F000F000FUL;
				bits = (bits | (bits << 6)) & 0x0303030303030303UL;
			}
			else if ( bitcount == 3 )
			{
				bits = (ReadBe32Padded( br.Buf, p ) >> (8 - bitpos)) & 0xFFFFFFu;
				p += 3;
				bits = (bits | (bits << 20)) & 0xFFF00000FFFUL;
				bits = (bits | (bits << 10)) & 0x3F003F003F003FUL;
				bits = (bits | (bits << 5)) & 0x0707070707070707UL;
			}
			else
			{
				throw new InvalidDataException( $"Oodle: unexpected Golomb-Rice bitcount {bitcount}." );
			}

			bytes.Clear();
			var len = Math.Min( dst.Length, 8 );
			dst[..len].CopyTo( bytes );
			var val = (BinaryPrimitives.ReadUInt64LittleEndian( bytes ) << bitcount) + BinaryPrimitives.ReverseEndianness( bits );
			BinaryPrimitives.WriteUInt64LittleEndian( bytes, val );
			bytes[..len].CopyTo( dst );
			dst = dst[len..];
		}
	}

	internal static List<HuffRange> ConvertToRanges( int numSymbols, int p, ReadOnlySpan<byte> syms, ref BitReader bits )
	{
		var symIdx = 0;
		var symlen = numSymbols;

		if ( (p & 1) != 0 )
		{
			bits.Refill();
			int v = syms[symlen++];
			if ( v >= 8 )
				throw new InvalidDataException( "Oodle: invalid range initial space." );
			symIdx = bits.ReadBitsNoRefill( v + 1 ) + (1 << (v + 1)) - 1;
		}

		var symsUsed = 0;
		var numRanges = p >> 1;
		var ranges = new List<HuffRange>( numRanges + 1 );

		for ( var i = 0; i < numRanges; i++ )
		{
			bits.Refill();
			int v = syms[symlen++];
			if ( v >= 9 )
				throw new InvalidDataException( "Oodle: invalid range count bits." );
			var num = bits.ReadBitsNoRefillZero( v ) + (1 << v);
			v = syms[symlen++];
			if ( v >= 8 )
				throw new InvalidDataException( "Oodle: invalid range space bits." );
			var space = bits.ReadBitsNoRefill( v + 1 ) + (1 << (v + 1)) - 1;
			ranges.Add( new HuffRange( (ushort)symIdx, (ushort)num ) );
			symsUsed += num;
			symIdx += num + space;
		}

		if ( symIdx >= 256 || symsUsed >= numSymbols || symIdx + numSymbols - symsUsed > 256 )
			throw new InvalidDataException( "Oodle: invalid symbol ranges." );

		ranges.Add( new HuffRange( (ushort)symIdx, (ushort)(numSymbols - symsUsed) ) );
		return ranges;
	}

	private int DecodeRecursive( BufPtr srcOrg, int srcSize, BufPtr output, int outputSize, BufPtr scratch )
	{
		if ( srcSize < 6 )
			throw new InvalidDataException( "Oodle: recursive chunk too small." );
		var srcBuf = srcOrg.Buf;
		var p = srcOrg.Pos;
		var srcEnd = p + srcSize;
		var outputEnd = output.Pos + outputSize;

		int b = srcBuf[p];
		var n = b & 0x7F;
		if ( n < 2 )
			throw new InvalidDataException( "Oodle: invalid recursive count." );

		if ( (b & 0x80) == 0 )
		{
			p++;
			var dst = output;
			for ( var i = 0; i < n; i++ )
			{
				var dec = DecodeBytes( ref dst, new BufPtr( srcBuf, p ), srcEnd, out var decodedSize, outputEnd - dst.Pos, true, scratch );
				dst += decodedSize;
				p += dec;
			}
			if ( dst.Pos != outputEnd )
				throw new InvalidDataException( "Oodle: recursive output size mismatch." );
			return p - srcOrg.Pos;
		}
		else
		{
			var single = new (BufPtr, int)[1];
			var dec = DecodeMultiArray( srcOrg, srcEnd, output, outputEnd, single, out var decodedSize, true, scratch );
			if ( output.Pos + decodedSize != outputEnd )
				throw new InvalidDataException( "Oodle: multi-array recursive size mismatch." );
			return dec;
		}
	}

	private static readonly uint[] BitMasks =
	[
		0x1, 0x3, 0x7, 0xF, 0x1F, 0x3F, 0x7F, 0xFF,
		0x1FF, 0x3FF, 0x7FF, 0xFFF, 0x1FFF, 0x3FFF, 0x7FFF, 0xFFFF,
		0x1FFFF, 0x3FFFF, 0x7FFFF, 0xFFFFF, 0x1FFFFF, 0x3FFFFF, 0x7FFFFF, 0xFFFFFF,
		0x1FFFFFF, 0x3FFFFFF, 0x7FFFFFF, 0xFFFFFFF, 0x1FFFFFFF, 0x3FFFFFFF, 0x7FFFFFFF, 0xFFFFFFFF,
	];

	internal int DecodeMultiArray( BufPtr srcOrg, int srcEnd, BufPtr dst, int dstEnd, Span<(BufPtr Ptr, int Size)> arrayData, out int totalSizeOut, bool forceMemmove, BufPtr scratch )
	{
		var srcBuf = srcOrg.Buf;
		var p = srcOrg.Pos;
		if ( srcEnd - p < 4 )
			throw new InvalidDataException( "Oodle: truncated multi-array header." );

		int numArrays = srcBuf[p++];
		if ( (numArrays & 0x80) == 0 )
			throw new InvalidDataException( "Oodle: invalid multi-array marker." );
		numArrays &= 0x3F;

		var totalSize = 0;
		if ( numArrays == 0 )
		{
			for ( var i = 0; i < arrayData.Length; i++ )
			{
				var chunkDst = dst;
				var dec = DecodeBytes( ref chunkDst, new BufPtr( srcBuf, p ), srcEnd, out var decodedSize, dstEnd - dst.Pos, forceMemmove, scratch );
				dst += decodedSize;
				arrayData[i] = (chunkDst, decodedSize);
				p += dec;
				totalSize += decodedSize;
			}
			totalSizeOut = totalSize;
			return p - srcOrg.Pos;
		}

		var entropyPtr = new BufPtr[63];
		var entropySize = new int[63];
		var scratchCur = scratch;

		for ( var i = 0; i < numArrays; i++ )
		{
			var chunkDst = scratchCur;
			var dec = DecodeBytes( ref chunkDst, new BufPtr( srcBuf, p ), srcEnd, out var decodedSize, int.MaxValue, forceMemmove, scratchCur );
			entropyPtr[i] = chunkDst;
			entropySize[i] = decodedSize;
			scratchCur += decodedSize;
			totalSize += decodedSize;
			p += dec;
		}
		totalSizeOut = totalSize;

		if ( srcEnd - p < 3 )
			throw new InvalidDataException( "Oodle: truncated multi-array intervals." );

		int q = BinaryPrimitives.ReadUInt16LittleEndian( srcBuf.AsSpan( p ) );
		p += 2;

		var numIndexes = GetBlockSize( srcBuf, p, srcEnd, totalSize );
		var numLens = numIndexes - arrayData.Length;

		var intervalLenLog2 = scratchCur;
		scratchCur += numIndexes;
		var intervalIndexes = scratchCur;
		scratchCur += numIndexes;

		if ( (q & 0x8000) != 0 )
		{
			var n = DecodeBytes( ref intervalIndexes, new BufPtr( srcBuf, p ), srcEnd, out var sizeOut, numIndexes, true, scratchCur );
			if ( sizeOut != numIndexes )
				throw new InvalidDataException( "Oodle: multi-array index count mismatch." );
			p += n;
			for ( var i = 0; i < numIndexes; i++ )
			{
				var t = intervalIndexes.Buf[intervalIndexes.Pos + i];
				intervalLenLog2.Buf[intervalLenLog2.Pos + i] = (byte)(t >> 4);
				intervalIndexes.Buf[intervalIndexes.Pos + i] = (byte)(t & 0xF);
			}
			numLens = numIndexes;
		}
		else
		{
			var lenLog2ChunkSize = numIndexes - arrayData.Length;
			var n = DecodeBytes( ref intervalIndexes, new BufPtr( srcBuf, p ), srcEnd, out var sizeOut, numIndexes, false, scratchCur );
			if ( sizeOut != numIndexes )
				throw new InvalidDataException( "Oodle: multi-array index size mismatch." );
			p += n;
			n = DecodeBytes( ref intervalLenLog2, new BufPtr( srcBuf, p ), srcEnd, out sizeOut, lenLog2ChunkSize, false, scratchCur );
			if ( sizeOut != lenLog2ChunkSize )
				throw new InvalidDataException( "Oodle: multi-array lenlog2 size mismatch." );
			p += n;
			for ( var i = 0; i < lenLog2ChunkSize; i++ )
				if ( intervalLenLog2.Buf[intervalLenLog2.Pos + i] > 16 )
					throw new InvalidDataException( "Oodle: multi-array lenlog2 > 16." );
		}

		var decodedIntervals = new uint[numLens];
		var varbitsCompLen = q & 0x3FFF;
		if ( varbitsCompLen > srcEnd - p )
			throw new InvalidDataException( "Oodle: multi-array varbits overflow." );

		var f = p;
		uint bitsF = 0;
		var bitposF = 24;
		var srcEndActual = p + varbitsCompLen;
		var b = srcEndActual;
		uint bitsB = 0;
		var bitposB = 24;

		var outIdx = 0;
		for ( var i = 0; i < numLens / 2; i++ )
		{
			bitsF |= ReadBe32Padded( srcBuf, f ) >> (24 - bitposF);
			f += (bitposF + 7) >> 3;

			bitsB |= ReadLe32Padded( srcBuf, b - 4 ) >> (24 - bitposB);
			b -= (bitposB + 7) >> 3;

			int numbitsF = intervalLenLog2.Buf[intervalLenLog2.Pos + i * 2];
			int numbitsB = intervalLenLog2.Buf[intervalLenLog2.Pos + i * 2 + 1];

			bitsF = BitOperations.RotateLeft( bitsF | 1u, numbitsF );
			bitposF += numbitsF - 8 * ((bitposF + 7) >> 3);

			bitsB = BitOperations.RotateLeft( bitsB | 1u, numbitsB );
			bitposB += numbitsB - 8 * ((bitposB + 7) >> 3);

			var valueF = bitsF & BitMasks[numbitsF];
			bitsF &= ~BitMasks[numbitsF];
			var valueB = bitsB & BitMasks[numbitsB];
			bitsB &= ~BitMasks[numbitsB];

			decodedIntervals[outIdx++] = valueF;
			decodedIntervals[outIdx++] = valueB;
		}

		if ( (numLens & 1) == 1 )
		{
			bitsF |= ReadBe32Padded( srcBuf, f ) >> (24 - bitposF);
			int numbitsF = intervalLenLog2.Buf[intervalLenLog2.Pos + numLens - 1];
			bitsF = BitOperations.RotateLeft( bitsF | 1u, numbitsF );
			decodedIntervals[outIdx++] = bitsF & BitMasks[numbitsF];
		}

		if ( intervalIndexes.Buf[intervalIndexes.Pos + numIndexes - 1] != 0 )
			throw new InvalidDataException( "Oodle: multi-array missing terminator." );

		var indi = 0;
		var leni = 0;
		var incrementLeni = (q & 0x8000) != 0;

		for ( var a = 0; a < arrayData.Length; a++ )
		{
			var start = dst;
			if ( indi >= numIndexes )
				throw new InvalidDataException( "Oodle: multi-array index underflow." );
			while ( true )
			{
				int source = intervalIndexes.Buf[intervalIndexes.Pos + indi++];
				if ( source == 0 )
					break;
				if ( source > numArrays || leni >= numLens )
					throw new InvalidDataException( "Oodle: multi-array invalid source or len." );
				var curLen = (int)decodedIntervals[leni++];
				if ( curLen > entropySize[source - 1] || curLen > dstEnd - dst.Pos )
					throw new InvalidDataException( "Oodle: multi-array interval exceeds buffer." );
				var blksrc = entropyPtr[source - 1];
				entropySize[source - 1] -= curLen;
				entropyPtr[source - 1] = blksrc + curLen;
				Buffer.BlockCopy( blksrc.Buf, blksrc.Pos, dst.Buf, dst.Pos, curLen );
				dst += curLen;
			}
			if ( incrementLeni )
				leni++;
			arrayData[a] = (start, dst.Pos - start.Pos);
		}

		if ( indi != numIndexes || leni != numLens )
			throw new InvalidDataException( "Oodle: multi-array trailing intervals." );
		for ( var i = 0; i < numArrays; i++ )
			if ( entropySize[i] != 0 )
				throw new InvalidDataException( "Oodle: multi-array unconsumed entropy bytes." );

		return srcEndActual - srcOrg.Pos;
	}

	private static int GetBlockSize( byte[] srcBuf, int p, int srcEnd, int destCapacity )
	{
		var chunkType = (srcBuf[p] >> 4) & 7;
		if ( chunkType == 0 )
		{
			int rawSize;
			if ( srcBuf[p] >= 0x80 )
			{
				rawSize = ((srcBuf[p] << 8) | srcBuf[p + 1]) & 0xFFF;
				p += 2;
			}
			else
			{
				rawSize = ReadBe24( srcBuf, p );
				if ( (rawSize & ~0x3FFFF) != 0 )
					throw new InvalidDataException( "Oodle: invalid raw block size." );
				p += 3;
			}
			if ( rawSize > destCapacity || rawSize > srcEnd - p )
				throw new InvalidDataException( "Oodle: raw block size out of range." );
			return rawSize;
		}
		if ( chunkType >= 6 )
			throw new InvalidDataException( "Oodle: invalid block chunk type." );

		int srcSize, dstSize;
		if ( srcBuf[p] >= 0x80 )
		{
			var bits = ReadBe24( srcBuf, p );
			srcSize = bits & 0x3FF;
			dstSize = srcSize + ((bits >> 10) & 0x3FF) + 1;
			p += 3;
		}
		else
		{
			var bits = BinaryPrimitives.ReadUInt32BigEndian( srcBuf.AsSpan( p + 1 ) );
			srcSize = (int)(bits & 0x3FFFF);
			dstSize = (int)((((bits >> 18) | ((uint)srcBuf[p] << 14)) & 0x3FFFF) + 1);
			if ( srcSize >= dstSize )
				throw new InvalidDataException( "Oodle: invalid long block size." );
			p += 5;
		}
		if ( srcSize > srcEnd - p || dstSize > destCapacity )
			throw new InvalidDataException( "Oodle: block size exceeds capacity." );
		return dstSize;
	}

	private int DecodeRle( BufPtr src, int srcSize, BufPtr dst, int dstSize, BufPtr scratch )
	{
		if ( srcSize == 0 )
			throw new InvalidDataException( "Oodle: empty RLE chunk." );
		if ( srcSize == 1 )
		{
			dst.Buf.AsSpan( dst.Pos, dstSize ).Fill( src.Buf[src.Pos] );
			return 1;
		}

		if ( src.Buf[src.Pos] != 0 )
		{
			var dstPtr = scratch;
			var n = DecodeBytes( ref dstPtr, src, src.Pos + srcSize, out var decSize, int.MaxValue, true, scratch );
			if ( n <= 0 )
				throw new InvalidDataException( "Oodle: RLE command decode failed." );
			var cmdLen = srcSize - n + decSize;
			Buffer.BlockCopy( src.Buf, src.Pos + n, dstPtr.Buf, dstPtr.Pos + decSize, srcSize - n );
			DecodeRleUnpacked( dstPtr.Buf, dstPtr.Pos, dstPtr.Pos + cmdLen, dst.Buf, dst.Pos, dstSize );
		}
		else
		{
			DecodeRleUnpacked( src.Buf, src.Pos + 1, src.Pos + srcSize, dst.Buf, dst.Pos, dstSize );
		}
		return srcSize;
	}

	private static void DecodeRleUnpacked( byte[] cmdBuf, int cmdPtr, int cmdEnd, byte[] dstBuf, int dst, int dstSize )
	{
		var dstEnd = dst + dstSize;
		byte rleByte = 0;

		while ( cmdPtr < cmdEnd )
		{
			int cmd = cmdBuf[cmdEnd - 1];
			if ( cmd == 0 || cmd > 0x2F )
			{
				cmdEnd--;
				var copy = ~cmd & 0xF;
				var rle = cmd >> 4;
				if ( copy + rle > dstEnd - dst || copy > cmdEnd - cmdPtr )
					throw new InvalidDataException( "Oodle: RLE short cmd overflow." );
				Buffer.BlockCopy( cmdBuf, cmdPtr, dstBuf, dst, copy );
				cmdPtr += copy;
				dst += copy;
				dstBuf.AsSpan( dst, rle ).Fill( rleByte );
				dst += rle;
			}
			else if ( cmd >= 0x10 )
			{
				cmdEnd -= 2;
				var data = BinaryPrimitives.ReadUInt16LittleEndian( cmdBuf.AsSpan( cmdEnd ) ) - 4096;
				var copy = data & 0x3F;
				var rle = data >> 6;
				if ( copy + rle > dstEnd - dst || copy > cmdEnd - cmdPtr )
					throw new InvalidDataException( "Oodle: RLE medium cmd overflow." );
				Buffer.BlockCopy( cmdBuf, cmdPtr, dstBuf, dst, copy );
				cmdPtr += copy;
				dst += copy;
				dstBuf.AsSpan( dst, rle ).Fill( rleByte );
				dst += rle;
			}
			else if ( cmd == 1 )
			{
				rleByte = cmdBuf[cmdPtr++];
				cmdEnd--;
			}
			else if ( cmd >= 9 )
			{
				cmdEnd -= 2;
				var rle = (BinaryPrimitives.ReadUInt16LittleEndian( cmdBuf.AsSpan( cmdEnd ) ) - 0x8FF) * 128;
				if ( rle > dstEnd - dst )
					throw new InvalidDataException( "Oodle: RLE long fill overflow." );
				dstBuf.AsSpan( dst, rle ).Fill( rleByte );
				dst += rle;
			}
			else
			{
				cmdEnd -= 2;
				var copy = (BinaryPrimitives.ReadUInt16LittleEndian( cmdBuf.AsSpan( cmdEnd ) ) - 511) * 64;
				if ( copy > cmdEnd - cmdPtr || copy > dstEnd - dst )
					throw new InvalidDataException( "Oodle: RLE long copy overflow." );
				Buffer.BlockCopy( cmdBuf, cmdPtr, dstBuf, dst, copy );
				dst += copy;
				cmdPtr += copy;
			}
		}

		if ( cmdPtr != cmdEnd || dst != dstEnd )
			throw new InvalidDataException( "Oodle: RLE did not terminate cleanly." );
	}

	private static int DecodeTans( BufPtr src, int srcSize, BufPtr dst, int dstSize )
	{
		if ( srcSize < 8 || dstSize < 5 )
			throw new InvalidDataException( "Oodle: TANS chunk too small." );

		var srcBuf = src.Buf;
		var p = src.Pos;
		var srcEnd = p + srcSize;

		var br = new BitReader( srcBuf, p, srcEnd );
		br.Refill();
		if ( br.ReadBitNoRefill() )
			throw new InvalidDataException( "Oodle: TANS reserved bit set." );
		var lBits = br.ReadBitsNoRefill( 2 ) + 8;

		var tansData = TansDecoder.DecodeTable( ref br, lBits );
		p = br.Pos - (24 - br.BitPos) / 8;
		if ( p >= srcEnd )
			throw new InvalidDataException( "Oodle: TANS table overflow." );

		var decoder = new TansDecoder
		{
			SrcBuf = srcBuf,
			DstBuf = dst.Buf,
			Dst = dst.Pos,
			DstEnd = dst.Pos + dstSize - 5,
			Lut = TansDecoder.InitLut( tansData, lBits ),
		};

		var lMask = (1UL << lBits) - 1;
		ulong bitsF = BinaryPrimitives.ReadUInt32LittleEndian( srcBuf.AsSpan( p ) );
		p += 4;
		srcEnd -= 4;
		ulong bitsB = BinaryPrimitives.ReadUInt32BigEndian( srcBuf.AsSpan( srcEnd ) );
		var bitposF = 32;
		var bitposB = 32;

		decoder.State[0] = (int)(bitsF & lMask);
		decoder.State[1] = (int)(bitsB & lMask);
		bitsF >>= lBits;
		bitposF -= lBits;
		bitsB >>= lBits;
		bitposB -= lBits;

		decoder.State[2] = (int)(bitsF & lMask);
		decoder.State[3] = (int)(bitsB & lMask);
		bitsF >>= lBits;
		bitposF -= lBits;
		bitsB >>= lBits;
		bitposB -= lBits;

		bitsF |= (ulong)ReadLe32Padded( srcBuf, p ) << bitposF;
		p += (31 - bitposF) >> 3;
		bitposF |= 24;

		decoder.State[4] = (int)(bitsF & lMask);
		bitsF >>= lBits;
		bitposF -= lBits;

		decoder.BitsF = bitsF;
		decoder.PtrF = p - (bitposF >> 3);
		decoder.BitPosF = bitposF & 7;

		decoder.BitsB = bitsB;
		decoder.PtrB = srcEnd + (bitposB >> 3);
		decoder.BitPosB = bitposB & 7;

		decoder.Decode();
		return srcSize;
	}
}
