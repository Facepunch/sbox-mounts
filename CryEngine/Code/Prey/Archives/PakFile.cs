using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Prey.Archives;

/// <summary>
/// One of the game's archives: a zip whose list and files are scrambled, each with one of sixteen keys that come wrapped
/// in the comment at its end (CryEngine calls it a key table). Safe to read from several threads at once.
/// </summary>
internal sealed class PakFile
{
	/// <summary>A file in the archive.</summary>
	public readonly record struct Entry( string Name, ushort Method, uint Crc, uint Packed, uint Size, uint Offset );

	const int EndSize = 22, CommentSize = 2320, KeyCount = 16;

	readonly Func<Stream> open;
	readonly Twofish[] ciphers;

	public List<Entry> Files { get; } = new();

	PakFile( Func<Stream> open, Twofish[] ciphers ) => (this.open, this.ciphers) = (open, ciphers);

	/// <summary>Reads an archive's list of files. Null when it isn't one, or it's locked with a key that isn't this one.</summary>
	public static PakFile Open( Func<Stream> open, ArchiveKey key )
	{
		using var stream = open();
		int tailSize = (int)Math.Min( stream.Length, EndSize + CommentSize + 1024 );
		var tail = new byte[tailSize];
		stream.Seek( -tailSize, SeekOrigin.End );
		stream.ReadExactly( tail );

		int end = tail.AsSpan().LastIndexOf( "PK\x05\x06"u8 );
		if ( end < 0 )
			return null;

		var record = tail.AsSpan( end );
		uint listSize = BinaryPrimitives.ReadUInt32LittleEndian( record.Slice( 12 ) ), listOffset = BinaryPrimitives.ReadUInt32LittleEndian( record.Slice( 16 ) );
		var comment = record.Slice( EndSize );
		var list = new byte[listSize];
		stream.Seek( listOffset, SeekOrigin.Begin );
		stream.ReadExactly( list );

		Twofish[] ciphers = null;
		if ( comment.Length >= CommentSize && BinaryPrimitives.ReadUInt16LittleEndian( comment.Slice( 4 ) ) == 3 )
		{
			// Two headers (8 and 132 bytes), then a size, where to count from, and the keys
			var wrapped = comment.Slice( 8 + 132 + 4 );
			var start = key?.Unwrap( wrapped.Slice( 0, ArchiveKey.MessageSize ) );
			if ( start is not { Length: 16 } )
				return null;

			ciphers = new Twofish[KeyCount];
			for ( int i = 0; i < KeyCount; i++ )
			{
				if ( key.Unwrap( wrapped.Slice( ArchiveKey.MessageSize * (i + 1), ArchiveKey.MessageSize ) ) is not { Length: 16 } unwrapped )
					return null;
				ciphers[i] = new Twofish( unwrapped );
			}
			ciphers[0].Apply( list, start );
		}

		var pak = new PakFile( open, ciphers );
		for ( int at = 0; at + 46 <= list.Length; )
		{
			var entry = list.AsSpan( at );
			if ( BinaryPrimitives.ReadUInt32LittleEndian( entry ) != 0x02014b50 )
				throw new InvalidDataException( "The archive's list of files is damaged" );

			int name = BinaryPrimitives.ReadUInt16LittleEndian( entry.Slice( 28 ) );
			int extra = BinaryPrimitives.ReadUInt16LittleEndian( entry.Slice( 30 ) ), note = BinaryPrimitives.ReadUInt16LittleEndian( entry.Slice( 32 ) );
			pak.Files.Add( new Entry(
				Encoding.Latin1.GetString( entry.Slice( 46, name ) ).Replace( '\\', '/' ),
				BinaryPrimitives.ReadUInt16LittleEndian( entry.Slice( 10 ) ),
				BinaryPrimitives.ReadUInt32LittleEndian( entry.Slice( 16 ) ),
				BinaryPrimitives.ReadUInt32LittleEndian( entry.Slice( 20 ) ),
				BinaryPrimitives.ReadUInt32LittleEndian( entry.Slice( 24 ) ),
				BinaryPrimitives.ReadUInt32LittleEndian( entry.Slice( 42 ) ) ) );
			at += 46 + name + extra + note;
		}
		return pak;
	}

	public byte[] Read( Entry entry )
	{
		var data = ReadPacked( entry, 0, (int)entry.Packed );
		if ( IsStored( entry ) )
			return data;

		var result = new byte[entry.Size];
		using var deflate = new DeflateStream( new MemoryStream( data ), CompressionMode.Decompress );
		deflate.ReadExactly( result );
		return result;
	}

	/// <summary>A part of a file. One that's packed is read whole for it.</summary>
	public byte[] Read( Entry entry, long from, int count )
		=> IsStored( entry ) ? ReadPacked( entry, from, count ) : Read( entry ).AsSpan( (int)from, count ).ToArray();

	static bool IsStored( Entry entry ) => entry.Method is 0 or 13;

	byte[] ReadPacked( Entry entry, long from, int count )
	{
		if ( from < 0 || count < 0 || from + count > entry.Packed )
			throw new InvalidDataException( $"{entry.Name} ends before that" );

		var data = new byte[count];
		using ( var stream = open() )
		{
			Span<byte> header = stackalloc byte[30];
			stream.Seek( entry.Offset, SeekOrigin.Begin );
			stream.ReadExactly( header );

			// The header in front of a file can be scrambled too: then its name is as in the list, and it has no extras
			int skip = header.StartsWith( "PK\x03\x04"u8 )
				? BinaryPrimitives.ReadUInt16LittleEndian( header.Slice( 26 ) ) + BinaryPrimitives.ReadUInt16LittleEndian( header.Slice( 28 ) )
				: entry.Name.Length;
			stream.Seek( skip + from, SeekOrigin.Current );
			stream.ReadExactly( data );
		}

		if ( entry.Method is 11 or 12 or 13 or 14 && ciphers is not null )
		{
			Span<byte> start = stackalloc byte[16];
			BinaryPrimitives.WriteUInt32LittleEndian( start, entry.Size ^ entry.Packed << 12 );
			BinaryPrimitives.WriteUInt32LittleEndian( start.Slice( 4 ), entry.Packed == 0 ? 1u : 0u );
			BinaryPrimitives.WriteUInt32LittleEndian( start.Slice( 8 ), entry.Crc ^ entry.Packed << 12 );
			BinaryPrimitives.WriteUInt32LittleEndian( start.Slice( 12 ), (entry.Size == 0 ? 1u : 0u) ^ entry.Packed );
			ciphers[(int)(~(entry.Crc >> 2) & 15)].Apply( data, start, from );
		}
		return data;
	}
}
