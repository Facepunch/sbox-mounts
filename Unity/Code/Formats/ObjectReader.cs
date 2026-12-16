using System.Buffers.Binary;
using System.Text;

namespace Unity;

/// <summary>Reads one serialized object's fields in declaration order.</summary>
internal sealed class ObjectReader( SerializedFile file, byte[] data, int start, int length )
{
	int position = start;
	readonly int end = start + length;

	public int Remaining => end - position;

	public ReadOnlySpan<byte> Take( int count )
	{
		if ( count < 0 || count > Remaining )
			throw new InvalidDataException( $"Unity object in {file?.Name} ends early." );
		var span = data.AsSpan( position, count );
		position += count;
		return span;
	}

	public void Skip( int count ) => Take( count );

	/// <summary>Fields narrower than four bytes, strings and arrays pad to the next four-byte boundary.</summary>
	public void Align() => Skip( -(position - start) & 3 );

	public byte Byte() => Take( 1 )[0];
	public bool Bool() => Byte() != 0;
	public short Int16() => BinaryPrimitives.ReadInt16LittleEndian( Take( 2 ) );
	public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
	public int Int32() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );
	public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian( Take( 4 ) );
	public long Int64() => BinaryPrimitives.ReadInt64LittleEndian( Take( 8 ) );
	public float Single() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
	public Vector2 Vector2() => new( Single(), Single() );
	public Vector3 Vector3() => new( Single(), Single(), Single() );
	public Vector4 Vector4() => new( Single(), Single(), Single(), Single() );
	public Rotation Quaternion() => new( Single(), Single(), Single(), Single() );
	public Color Color() => new( Single(), Single(), Single(), Single() );

	public string String()
	{
		var text = Encoding.UTF8.GetString( Take( Int32() ) );
		Align();
		return text;
	}

	public ObjectRef Reference()
	{
		int index = Int32();
		return file.Resolve( index, Int64() );
	}

	/// <summary>An array's length, checked against the smallest size its elements could have.</summary>
	public int Count( int elementSize = 1 )
	{
		int count = Int32();
		if ( count < 0 || (long)count * elementSize > Remaining )
			throw new InvalidDataException( $"Unity array in {file?.Name} has an invalid length of {count}." );
		return count;
	}

	public T[] Array<T>( Func<T> read )
	{
		var items = new T[Count()];
		for ( int i = 0; i < items.Length; i++ ) items[i] = read();
		return items;
	}

	public byte[] Bytes()
	{
		var bytes = Take( Count() ).ToArray();
		Align();
		return bytes;
	}
}
