using System;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace FromSoftware;

/// <summary>
/// Bounds-checked random access to a file's contents, unwrapping DCX compression. Data is only
/// inflated as far as the furthest byte asked for, so reading an archive's header stays cheap.
/// </summary>
sealed class ArchiveData : IDisposable
{
	const int DcxHeaderSize = 0x4E;
	const int MaxSize = 1 << 30;

	readonly Stream _stream;
	byte[] _buffer = [];
	int _available;
	bool _isBroken;

	public int Length { get; }

	ArchiveData( Stream stream, int length )
	{
		_stream = stream;
		Length = length;
	}

	/// <summary>Takes ownership of the stream.</summary>
	public static ArchiveData Open( Stream stream )
	{
		try
		{
			var header = new byte[DcxHeaderSize];
			var read = stream.ReadAtLeast( header, header.Length, false );

			if ( !header.AsSpan( 0, 4 ).SequenceEqual( "DCX\0"u8 ) )
			{
				stream.Position = 0;
				return new ArchiveData( stream, CheckSize( stream.Length ) );
			}

			// DCX is big-endian, unlike everything it wraps
			if ( read < header.Length
				|| !header.AsSpan( 0x18, 4 ).SequenceEqual( "DCS\0"u8 )
				|| !header.AsSpan( 0x24, 8 ).SequenceEqual( "DCP\0DFLT"u8 )
				|| !header.AsSpan( 0x44, 4 ).SequenceEqual( "DCA\0"u8 )
				|| BinaryPrimitives.ReadUInt32BigEndian( header.AsSpan( 0x48 ) ) != 8
				|| (header[0x4C] & 0x0F) != 8 )
				throw new InvalidDataException( "Unsupported DCX header" );

			var size = CheckSize( BinaryPrimitives.ReadUInt32BigEndian( header.AsSpan( 0x1C ) ) );

			// The payload is zlib. Its two header bytes are read above, which leaves plain deflate.
			return new ArchiveData( new DeflateStream( stream, CompressionMode.Decompress ), size );
		}
		catch
		{
			stream.Dispose();
			throw;
		}
	}

	static int CheckSize( long size ) => size is >= 0 and <= MaxSize
		? (int)size
		: throw new InvalidDataException( $"Invalid file size {size}" );

	public ReadOnlySpan<byte> Slice( long offset, long count )
	{
		if ( offset < 0 || count < 0 || offset > Length || count > Length - offset )
			throw new InvalidDataException( $"Range {offset}+{count} is outside the file ({Length} bytes)" );

		Fill( (int)(offset + count) );
		return _buffer.AsSpan( (int)offset, (int)count );
	}

	void Fill( int end )
	{
		if ( end <= _available ) return;

		if ( end > _buffer.Length )
			Array.Resize( ref _buffer, (int)Math.Min( Length, Math.Max( end, _buffer.Length * 2L ) ) );

		// After a failed read nobody knows where the stream is, and what came next would be read as something else
		if ( _isBroken ) throw new InvalidDataException( "The file is damaged" );
		_isBroken = true;
		try
		{
			_stream.ReadExactly( _buffer, _available, end - _available );
		}
		catch ( EndOfStreamException e )
		{
			throw new InvalidDataException( "The file ends early", e );
		}

		_isBroken = false;
		_available = end;
	}

	public byte Byte( long offset ) => Slice( offset, 1 )[0];
	public uint UInt32( long offset ) => BinaryPrimitives.ReadUInt32LittleEndian( Slice( offset, 4 ) );

	public int Int32( long offset ) => BinaryPrimitives.ReadInt32LittleEndian( Slice( offset, 4 ) );
	public ushort UInt16( long offset ) => BinaryPrimitives.ReadUInt16LittleEndian( Slice( offset, 2 ) );
	public short Int16( long offset ) => BinaryPrimitives.ReadInt16LittleEndian( Slice( offset, 2 ) );
	public float Single( long offset ) => BinaryPrimitives.ReadSingleLittleEndian( Slice( offset, 4 ) );
	public System.Numerics.Vector3 Vector3( long offset ) => new( Single( offset ), Single( offset + 4 ), Single( offset + 8 ) );

	/// <summary>Reads a null-terminated UTF-16 string.</summary>
	public string WideString( long offset )
	{
		var text = new StringBuilder();
		for ( var c = UInt16( offset ); c != 0; c = UInt16( offset += 2 ) )
			text.Append( (char)c );

		return text.ToString();
	}

	/// <summary>Reads a null-terminated string that must end before <paramref name="limit"/>.</summary>
	public string String( long offset, long limit )
	{
		var span = Slice( offset, limit - offset );
		var end = span.IndexOf( (byte)0 );
		return end >= 0
			? Encoding.Latin1.GetString( span[..end] )
			: throw new InvalidDataException( "Unterminated string" );
	}

	public void Dispose() => _stream.Dispose();
}
