using System;
using System.Buffers.Binary;
using System.Text;

namespace EvolutionEngine.Formats;

internal ref struct AssetReader( ReadOnlySpan<byte> data )
{
	ReadOnlySpan<byte> _data = data;

	public readonly int Left => _data.Length;
	public readonly ReadOnlySpan<byte> Rest => _data;

	public ReadOnlySpan<byte> Bytes( int count )
	{
		if ( (uint)count > (uint)_data.Length ) throw new InvalidDataException( $"Asset ends early: {count} bytes needed, {_data.Length} left" );
		var bytes = _data[..count];
		_data = _data[count..];
		return bytes;
	}

	public void Skip( int count ) => Bytes( count );
	public byte Byte() => Bytes( 1 )[0];
	public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian( Bytes( 2 ) );
	public int Int32() => BinaryPrimitives.ReadInt32LittleEndian( Bytes( 4 ) );
	public float Single() => BinaryPrimitives.ReadSingleLittleEndian( Bytes( 4 ) );
	public string String() => Encoding.UTF8.GetString( Bytes( Int32() ) );

	/// <summary>Reads a list length. Each entry needs at least <paramref name="entrySize"/> bytes, which rules out damaged counts.</summary>
	public int Count( int entrySize = 1 )
	{
		int count = Int32();
		return count >= 0 && (long)count * entrySize <= _data.Length ? count : throw new InvalidDataException( $"Implausible count {count}" );
	}
}
