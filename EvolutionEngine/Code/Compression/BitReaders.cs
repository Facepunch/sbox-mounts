using System;
using System.Buffers.Binary;
using System.Numerics;

namespace EvolutionEngine.Compression;

// Bit streams run either forwards from the first byte or backwards from the last one. Reading past the end
// yields zero bits, so callers compare the consumed size with the region to detect damaged data.

/// <summary>Reads the most significant bits first.</summary>
internal ref struct MsbReader( ReadOnlySpan<byte> data, bool backward = false )
{
	readonly ReadOnlySpan<byte> _data = data;
	readonly bool _backward = backward;
	int _bit;

	public readonly int BytesUsed => (_bit + 7) >> 3;
	public readonly bool Overrun => _bit > _data.Length * 8;

	public readonly uint Peek( int count ) => count == 0 ? 0 : (uint)(Window() >> (64 - count));

	public void Consume( int count ) => _bit += count;

	public uint Read( int count )
	{
		var value = Peek( count );
		_bit += count;
		return value;
	}

	/// <summary>Zero bits before the next one bit, 32 when there is none in the next 32 bits.</summary>
	public readonly int LeadingZeros() => BitOperations.LeadingZeroCount( Peek( 32 ) );

	readonly ulong Window()
	{
		int start = _bit >> 3;
		int left = _data.Length - start;
		ulong value = 0;
		if ( left >= 8 )
		{
			value = _backward ? BinaryPrimitives.ReadUInt64LittleEndian( _data[(left - 8)..] ) : BinaryPrimitives.ReadUInt64BigEndian( _data[start..] );
		}
		else
		{
			for ( int i = 0; i < 8; i++ )
				value = value << 8 | (i < left ? _data[_backward ? left - 1 - i : start + i] : 0u);
		}
		return value << (_bit & 7);
	}
}

/// <summary>Reads the least significant bits first through a 64-bit buffer.</summary>
internal ref struct LsbReader( ReadOnlySpan<byte> data, bool backward = false )
{
	readonly ReadOnlySpan<byte> _data = data;
	readonly bool _backward = backward;
	int _position;
	int _count;

	/// <summary>The next bits, at least 56 of them after <see cref="Refill"/>.</summary>
	public ulong Bits { get; private set; }

	public readonly int BytesUsed => (_position * 8 - _count + 7) >> 3;

	public void Refill()
	{
		int left = _data.Length - _position;
		if ( left >= 8 )
		{
			var next = _backward ? BinaryPrimitives.ReadUInt64BigEndian( _data[(left - 8)..] ) : BinaryPrimitives.ReadUInt64LittleEndian( _data[_position..] );
			Bits |= next << _count;
			int bytes = (63 - _count) >> 3;
			_position += bytes;
			_count += bytes * 8;
			return;
		}
		for ( ; _count <= 56; _count += 8, _position++ )
		{
			left = _data.Length - _position;
			if ( left > 0 ) Bits |= (ulong)_data[_backward ? left - 1 : _position] << _count;
		}
	}

	public void Consume( int count )
	{
		Bits >>= count;
		_count -= count;
	}

	public int Read( int count )
	{
		Refill();
		int value = (int)(Bits & ((1ul << count) - 1));
		Consume( count );
		return value;
	}
}
