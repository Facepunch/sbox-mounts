using System.Buffers.Binary;
using System.Text;

namespace DungeonKeeper2;

/// <summary>
/// A little endian cursor over a file held in memory. Reading past the end throws, which the loaders
/// report as a broken file.
/// </summary>
sealed class ByteReader
{
	public byte[] Data { get; }
	public int Position { get; set; }

	public ByteReader( byte[] data )
	{
		Data = data;
	}

	public int Length => Data.Length;
	public bool AtEnd => Position >= Data.Length;

	public byte ReadByte() => Data[Position++];

	public ushort ReadUInt16()
	{
		var value = BinaryPrimitives.ReadUInt16LittleEndian( Data.AsSpan( Position, 2 ) );
		Position += 2;
		return value;
	}

	public int ReadInt32()
	{
		var value = BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( Position, 4 ) );
		Position += 4;
		return value;
	}

	public uint ReadUInt32() => (uint)ReadInt32();

	public float ReadSingle()
	{
		var value = BinaryPrimitives.ReadSingleLittleEndian( Data.AsSpan( Position, 4 ) );
		Position += 4;
		return value;
	}

	public Vector3 ReadVector3() => new( ReadSingle(), ReadSingle(), ReadSingle() );

	public byte[] ReadBytes( int count )
	{
		var bytes = Data.AsSpan( Position, count ).ToArray();
		Position += count;
		return bytes;
	}

	/// <summary>A string that ends at its first null byte.</summary>
	public string ReadCString()
	{
		var length = Data.AsSpan( Position ).IndexOf( (byte)0 );
		if ( length < 0 ) throw new EndOfStreamException( "Unterminated string" );

		var value = Encoding.Latin1.GetString( Data, Position, length );
		Position += length + 1;
		return value;
	}

	/// <summary>A null padded string stored in a field of a fixed size.</summary>
	public string ReadFixedString( int size )
	{
		var value = FixedString( Data.AsSpan( Position, size ) );
		Position += size;
		return value;
	}

	public static string FixedString( ReadOnlySpan<byte> field )
	{
		var length = field.IndexOf( (byte)0 );
		return Encoding.Latin1.GetString( length < 0 ? field : field[..length] ).Trim();
	}
}
