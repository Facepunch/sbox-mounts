using System;
using System.IO;
using System.Text;

namespace UnrealEngine2.Formats;

internal sealed class ExportReader : BinaryReader
{
	readonly string[] names;
	readonly bool killingFloor;
	public long End { get; private set; }

	// FColor is serialized in RGBA order, independently of its native memory layout.
	public Color32[] ReadColors() => ReadPackedArray( 4, b => new Color32( b[0], b[1], b[2], b[3] ) );

	public ExportReader( Stream stream, UnrealPackage package, UnrealPackage.Export export )
		: this( stream, package, export.Offset, export.Size ) { }

	public ExportReader( Stream stream, UnrealPackage package, int offset, int size )
		: base( stream, Encoding.UTF8, leaveOpen: true )
	{
		names = package.Names;
		killingFloor = package.IsKillingFloor;
		stream.Position = offset;
		End = stream.Position + size;
	}

	public bool ReadTag( out PropertyTag tag ) => PropertyTag.Read( this, names, End, out tag );

	public bool ReadTag( PropertyTag parent, out PropertyTag tag ) => PropertyTag.Read( this, names, parent.End, out tag );

	public void ReadActorHeader( UnrealPackage.Export export )
	{
		if ( (export.Flags & 0x02000000) == 0 ) return; // RF_HasStack
		int node = this.ReadIndex();
		this.ReadIndex();
		Skip( 12 ); // Probe mask and latent action.
		if ( node != 0 ) this.ReadIndex();
	}

	public Vector2 ReadRange( PropertyTag parent )
	{
		var range = Vector2.Zero;
		while ( ReadTag( parent, out var field ) )
		{
			if ( field.Type == 4 && field.End - BaseStream.Position == sizeof(float) && field.Name == "Min" ) range.x = ReadSingle();
			if ( field.Type == 4 && field.End - BaseStream.Position == sizeof(float) && field.Name == "Max" ) range.y = ReadSingle();
			BaseStream.Position = field.End;
		}
		return range;
	}

	// UE2 class defaults follow the struct, state and class headers.
	public void SeekClassDefaults()
	{
		for ( int i = 0; i < 5; i++ ) this.ReadIndex(); // Super, next field, script text, children, friendly name.
		// Killing Floor's structs carry 4 more bytes here (checked against KFMod.KFMonsterFlame and Engine.SpriteEmitter).
		if ( killingFloor ) Skip( 4 );
		Skip( 8 ); // Source line and character position.
		SkipReplication( ReadInt32() );
		Skip( 22 + 4 + 16 ); // State masks, labels and flags, then class flags and GUID.
		int dependencies = this.ReadIndex();
		if ( dependencies < 0 || dependencies > (End - BaseStream.Position) / 9 ) throw new InvalidDataException( "Invalid class dependencies." );
		for ( int i = 0; i < dependencies; i++ ) { this.ReadIndex(); Skip( 8 ); }
		SkipNames(); // Imported packages.
		this.ReadIndex(); // Within class.
		this.ReadIndex(); // Config name.
		SkipNames(); // Hidden editor categories.

		void SkipNames()
		{
			int count = this.ReadIndex();
			if ( count < 0 || count > End - BaseStream.Position ) throw new InvalidDataException( "Invalid class name list." );
			for ( int i = 0; i < count; i++ ) this.ReadIndex();
		}
	}

	// Script length counts expanded object references. On disk each is a compact index.
	void SkipReplication( int size )
	{
		while ( size > 0 )
		{
			var token = ReadByte();
			size--;
			switch ( token )
			{
				case 0x01: // Instance variable
				case 0x2E: // Dynamic cast class
					this.ReadIndex();
					size -= 4;
					break;
				case 0x19: // Context of an instance variable, followed by skip distance and result size.
					if ( ReadByte() != 0x01 ) throw new NotSupportedException( "Unsupported replication context expression." );
					this.ReadIndex();
					Skip( 3 );
					size -= 8;
					break;
				case 0x18: // Short-circuit expression skip distance
					Skip( 2 );
					size -= 2;
					break;
				case 0x24: // Byte constant
				case 0x39: // Primitive cast
				case >= 0x60 and < 0x70: // Extended native function
					Skip( 1 );
					size--;
					break;
				case 0x16: // End of arguments
				case 0x25: // Integer zero
				case 0x2A: // None
				case 0x37: // Dynamic array length
				case 0x2D: // Boolean variable prefix
				case >= 0x70: // Native function
					break;
				default: throw new NotSupportedException( $"Unsupported replication token 0x{token:X2}." );
			}
		}
		if ( size != 0 ) throw new InvalidDataException( "Invalid replication script length." );
	}
	public Vector3 ReadVector() => new( ReadSingle(), ReadSingle(), ReadSingle() );
	public Angles ReadRotator()
	{
		const float degrees = 360f / 65536;
		return new Angles( -ReadInt32() * degrees, -ReadInt32() * degrees, ReadInt32() * degrees );
	}

	public Rotation ReadRotation() => new( ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle() );

	public void Skip( long bytes )
	{
		if ( bytes < 0 || bytes > End - BaseStream.Position ) throw new InvalidDataException( "Unexpected end of export." );
		BaseStream.Position += bytes;
	}

	public void SkipArray( int stride ) => Skip( (long)this.ReadIndex() * stride );

	public void SkipLazyArray( int stride )
	{
		int next = ReadInt32();
		long size = (long)this.ReadIndex() * stride;
		if ( BaseStream.Position + size != next ) throw new InvalidDataException( "Invalid lazy array boundary." );
		Skip( size );
	}

	public byte[] ReadBlock( int stride )
	{
		int bytes = checked(this.ReadIndex() * stride);
		if ( bytes < 0 || bytes > End - BaseStream.Position ) throw new InvalidDataException( "Invalid block size." );
		var data = new byte[bytes];
		BaseStream.ReadExactly( data );
		return data;
	}

	public T[] ReadPackedArray<T>( int stride, Func<ReadOnlySpan<byte>, T> decode )
	{
		const int bufferSize = 1536;
		if ( stride <= 0 || stride > bufferSize ) throw new ArgumentOutOfRangeException( nameof(stride) );
		int count = this.ReadIndex();
		if ( count < 0 || (long)count * stride > End - BaseStream.Position )
			throw new InvalidDataException( "Array exceeds its export." );
		if ( count == 0 ) return [];
		var values = new T[count];
		if ( BaseStream is MemoryStream memory && memory.TryGetBuffer( out var segment ) )
		{
			var bytes = segment.AsSpan( (int)memory.Position, checked(count * stride) );
			for ( int i = 0; i < values.Length; i++ ) values[i] = decode( bytes.Slice( i * stride, stride ) );
			memory.Position += bytes.Length;
			return values;
		}
		Span<byte> buffer = stackalloc byte[bufferSize];
		int capacity = buffer.Length / stride;
		for ( int start = 0; start < count; )
		{
			int length = Math.Min( count - start, capacity );
			var block = buffer[..(length * stride)];
			BaseStream.ReadExactly( block );
			for ( int i = 0; i < length; i++ ) values[start++] = decode( block.Slice( i * stride, stride ) );
		}
		return values;
	}

	public string ReadObjectName()
	{
		int index = this.ReadIndex();
		return (uint)index < names.Length ? names[index] : throw new InvalidDataException( "Invalid name reference." );
	}

	public T[] ReadArray<T>( PropertyTag property, Func<T> read )
	{
		var end = End;
		End = property.End;
		try { return ReadArray( 1, read ); }
		finally { End = end; }
	}

	public T[] ReadArray<T>( int minimumStride, Func<T> read )
	{
		int count = this.ReadIndex();
		if ( count < 0 || (long)count * minimumStride > End - BaseStream.Position )
			throw new InvalidDataException( "Array exceeds its export." );
		if ( count == 0 ) return [];
		var values = new T[count];
		for ( int i = 0; i < count; i++ ) values[i] = read();
		if ( BaseStream.Position > End ) throw new InvalidDataException( "Array exceeds its bounds." );
		return values;
	}
}
