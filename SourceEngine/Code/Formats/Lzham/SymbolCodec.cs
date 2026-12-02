// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal sealed class SymbolCodec
{
	private const int BitBufferSize = 64;
	private const uint ArithMinLength = 0x01000000;
	private const uint ArithProbBits = 11;
	private const uint ArithProbScale = 1u << (int)ArithProbBits;
	private const uint ArithProbMoveBits = 5;

	private ReadOnlyMemory<byte> _input;
	private int _bytePosition;
	private ulong _bitBuffer;
	private int _bitCount;
	private uint _arithValue;
	private uint _arithLength;

	public void StartDecoding( ReadOnlyMemory<byte> data )
	{
		_input = data;
		_bytePosition = 0;
		_bitBuffer = 0;
		_bitCount = 0;
		_arithValue = 0;
		_arithLength = 0;
	}

	public void StartArithmeticDecoding()
	{
		_arithValue = 0;
		_arithLength = 0;
		for ( int i = 0; i < 4; i++ )
		{
			uint val = ReadBitsInternal( 8 );
			_arithValue = ( _arithValue << 8 ) | val;
		}
		_arithLength = uint.MaxValue;
	}

	public uint ReadBits( int count )
	{
		if ( count == 0 )
			return 0;

		return ReadBitsInternal( count );
	}

	public uint PeekBits( int count )
	{
		if ( count == 0 )
			return 0;

		EnsureBits( count );
		return (uint)( _bitBuffer >> (BitBufferSize - count) );
	}

	public void RemoveBits( int count )
	{
		if ( count == 0 )
			return;

		EnsureBits( count );
		_bitBuffer <<= count;
		_bitCount -= count;
	}

	public void AlignToByte()
	{
		int remainder = _bitCount & 7;
		if ( remainder != 0 )
			RemoveBits( remainder );
	}

	public int RemoveByteFromBitBuffer()
	{
		if ( _bitCount < 8 )
			return -1;

		int result = (int)( _bitBuffer >> (BitBufferSize - 8) );
		_bitBuffer <<= 8;
		_bitCount -= 8;
		return result;
	}

	public int Decode( QuasiAdaptiveHuffmanModel model )
	{
		EnsureBits( BitBufferSize - 8 );

		var tables = model.Tables;
		ulong bits = _bitBuffer;
		uint k = (uint)( (bits >> (BitBufferSize - 16)) + 1 );
		int symbol;
		int len;

		if ( tables.TableBits > 0 && k <= tables.TableMaxCode )
		{
			int tableIndex = (int)( bits >> (BitBufferSize - (int)tables.TableBits) );
			uint entry = tableIndex < tables.Lookup.Length ? tables.Lookup[tableIndex] : uint.MaxValue;
			if ( entry == uint.MaxValue )
				throw new InvalidOperationException( "Invalid Huffman lookup entry encountered." );
			symbol = (int)( entry & 0xFFFF );
			len = (int)( entry >> 16 );
		}
		else
		{
			len = (int)tables.DecodeStartCodeSize;
			while (len <= PrefixCoding.MaxExpectedCodeSize)
			{
				if ( k <= tables.MaxCodes[len - 1] )
					break;
				len++;
			}

			int valPtr = tables.ValPointers[len - 1] + (int)( bits >> (BitBufferSize - len) );
			if ( valPtr < 0 || valPtr >= tables.SortedSymbolOrder.Length )
				throw new InvalidOperationException( "Corrupted Huffman stream." );
			symbol = tables.SortedSymbolOrder[valPtr];
		}

		_bitBuffer <<= len;
		_bitCount -= len;

		model.OnSymbolDecoded( symbol );
		return symbol;
	}

	public uint DecodeBit( AdaptiveBitModel model, bool updateModel = true )
	{
		if ( _arithLength == 0 )
			StartArithmeticDecoding();

		while ( _arithLength < ArithMinLength )
		{
			uint next = ReadBitsInternal( 8 );
			_arithValue = (_arithValue << 8) | next;
			_arithLength <<= 8;
		}

		uint x = model.Probability0 * (_arithLength >> (int)ArithProbBits);
		uint bit = _arithValue >= x ? 1u : 0u;

		if ( bit == 0 )
		{
			if ( updateModel ) model.Update( 0 );
			_arithLength = x;
		}
		else
		{
			if ( updateModel ) model.Update( 1 );
			_arithValue -= x;
			_arithLength -= x;
		}

		return bit;
	}

	private uint ReadBitsInternal( int count )
	{
		EnsureBits( count );
		uint result = (uint)( _bitBuffer >> (BitBufferSize - count) );
		_bitBuffer <<= count;
		_bitCount -= count;
		return result;
	}

	private void EnsureBits( int count )
	{
		var span = _input.Span;

		while ( _bitCount < count )
		{
			byte next = _bytePosition < span.Length ? span[_bytePosition++] : (byte)0;
			int shift = BitBufferSize - _bitCount - 8;
			_bitBuffer |= (ulong)next << shift;
			_bitCount += 8;
			if ( _bitCount > BitBufferSize )
				throw new InvalidOperationException( "Bit buffer overflowed." );
		}
	}
}
