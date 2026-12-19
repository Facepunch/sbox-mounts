using System.IO;

namespace PerfectDark.Formats;

/// <summary>Big-endian integer reads from a byte array.</summary>
public static class Be
{
	public static ushort U16( byte[] d, int o ) => (ushort)(d[o] << 8 | d[o + 1]);
	public static short S16( byte[] d, int o ) => (short)(d[o] << 8 | d[o + 1]);
	public static uint U32( byte[] d, int o ) => (uint)d[o] << 24 | (uint)d[o + 1] << 16 | (uint)d[o + 2] << 8 | d[o + 3];
	public static int S32( byte[] d, int o ) => (int)U32( d, o );
	public static float F32( byte[] d, int o ) => System.BitConverter.Int32BitsToSingle( S32( d, o ) );
}

/// <summary>Reads a stream of bits, most significant bit of each byte first.</summary>
public sealed class BitReader
{
	readonly byte[] _data;
	readonly int _end;
	int _pos;
	uint _acc;
	int _bits;

	public BitReader( byte[] data, int offset ) : this( data, offset, data.Length - offset ) { }

	public BitReader( byte[] data, int offset, int length )
	{
		_data = data;
		_pos = offset;
		_end = offset + length;
	}

	/// <summary>The index of the next byte not yet touched by a read.</summary>
	public int BytePosition => _pos;

	public int Read( int bits )
	{
		while ( _bits < bits )
		{
			if ( _pos >= _end ) throw new EndOfStreamException( "Bit stream ended early" );
			_acc = _acc << 8 | _data[_pos++];
			_bits += 8;
		}

		_bits -= bits;
		return (int)(_acc >> _bits & (uint)((1 << bits) - 1));
	}

	/// <summary>Drops any bits left over from a partly read byte.</summary>
	public void AlignToByte() => _bits = 0;
}
