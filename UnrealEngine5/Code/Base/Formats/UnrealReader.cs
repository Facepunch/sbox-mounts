using System.Buffers.Binary;
using System.Text;

namespace UnrealEngine5;

internal sealed class UnrealReader
{
	readonly byte[] data;
	public int Position { get; private set; }

	public UnrealReader( byte[] data, int start = 0, int? length = null )
	{
		this.data = data;
		Position = start;
		End = length.HasValue ? checked(start + length.Value) : data.Length;
	}

	public int End { get; }
	public int Remaining => End - Position;

	public ReadOnlySpan<byte> Take( int length )
	{
		if ( length < 0 || length > Remaining ) throw new EndOfStreamException();
		var bytes = data.AsSpan( Position, length );
		Position += length;
		return bytes;
	}

	public UnrealReader Slice( int length )
	{
		int start = Position;
		Take( length );
		return new UnrealReader( data, start, length );
	}

	public UnrealReader At( int offset )
	{
		if ( (uint)offset > Remaining ) throw new EndOfStreamException();
		return new UnrealReader( data, Position + offset, Remaining - offset );
	}

	public byte Byte() => Take( 1 )[0];
	public float Float() => BinaryPrimitives.ReadSingleLittleEndian( Take( 4 ) );
	public float Double() => (float)BinaryPrimitives.ReadDoubleLittleEndian( Take( 8 ) );
	// Unreal uses centimetres and +Y right. s&box uses inches and +Y left.
	public Vector3 Direction() => new( Double(), -Double(), Double() );
	public Vector3 Position3() => Direction() / 2.54f;
	public Rotation Quaternion() => new( -Double(), Double(), -Double(), Double() );
	public Rotation Rotator() => Rotation.From( -Double(), -Double(), Double() );
	public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian( Take( 2 ) );
	public int Int32() => BinaryPrimitives.ReadInt32LittleEndian( Take( 4 ) );
	public long Int64() => BinaryPrimitives.ReadInt64LittleEndian( Take( 8 ) );

	public int Count( int stride = 1 )
	{
		int count = Int32();
		if ( stride <= 0 || count < 0 || count > Remaining / stride ) throw new InvalidDataException( "Invalid array length." );
		return count;
	}

	public int[] ReadIndices() => Indices( Count( 4 ) );

	public int[] Indices( int count )
	{
		var indices = new int[count];
		for ( int i = 0; i < indices.Length; i++ ) indices[i] = Int32();
		return indices;
	}

	public void SkipArray( int stride ) => Take( Count( stride ) * stride );

	public ReadOnlyMemory<byte> Buffer( int stride )
	{
		if ( Int32() != stride ) throw new InvalidDataException( "Unexpected buffer stride." );
		int bytes = Count( stride ) * stride;
		int start = Position;
		Take( bytes );
		return data.AsMemory( start, bytes );
	}

	// Unversioned properties encode runs of schema indices, followed by a
	// zero mask. Only masked runs consume bits. Zero values have no payload.
	public Fields Properties()
	{
		int start = Position, maskBits = 0;
		ushort fragment;
		do
		{
			fragment = UInt16();
			if ( (fragment & 0x80) != 0 ) maskBits += fragment >> 9;
		} while ( (fragment & 0x100) == 0 );

		var runs = data.AsSpan( start, Position - start );
		int maskBytes = maskBits <= 16 ? (maskBits + 7) / 8 : ((maskBits + 31) / 32) * 4;
		return new Fields( runs, Take( maskBytes ) );
	}

	internal ref struct Fields( ReadOnlySpan<byte> runs, ReadOnlySpan<byte> zeros )
	{
		ReadOnlySpan<byte> remaining = runs;
		readonly ReadOnlySpan<byte> mask = zeros;
		int field, count, bit;
		bool masked;
		public readonly Fields GetEnumerator() => this;
		public int Current { get; private set; }

		public bool IsZero { get; private set; }

		public bool MoveNext() => MoveNext( includeZeros: false );

		public bool MoveNext( bool includeZeros )
		{
			while ( true )
			{
				while ( count == 0 )
				{
					if ( remaining.IsEmpty ) return false;
					int run = BinaryPrimitives.ReadUInt16LittleEndian( remaining );
					remaining = remaining[2..];
					field += run & 0x7f;
					masked = (run & 0x80) != 0;
					count = run >> 9;
				}

				count--;
				Current = field++;
				IsZero = masked && (mask[bit / 8] & (1 << (bit % 8))) != 0;
				if ( masked ) bit++;
				if ( includeZeros || !IsZero ) return true;
			}
		}
	}

	public ReadOnlySpan<char> AppendString( ref char[] buffer, int start )
	{
		int length = Int32();
		if ( length == 0 ) return buffer.AsSpan( 0, start );
		bool wide = length < 0;
		var bytes = wide ? Take( checked(-2 * length) )[..^2] : Take( length )[..^1];
		int capacity = checked(start + bytes.Length);
		if ( capacity > buffer.Length ) Array.Resize( ref buffer, capacity );
		int written = (wide ? Encoding.Unicode : Encoding.UTF8).GetChars( bytes, buffer.AsSpan( start ) );
		return buffer.AsSpan( 0, start + written );
	}

	public string String()
	{
		int length = Int32();
		if ( length == 0 ) return "";
		return length < 0
			? Encoding.Unicode.GetString( Take( checked(-2 * length) )[..^2] )
			: Encoding.UTF8.GetString( Take( length )[..^1] );
	}
}
