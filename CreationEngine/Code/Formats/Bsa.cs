using System.Buffers.Binary;
using System.Text;

namespace CreationEngine.Formats;

/// <summary>
/// A file inside a <see cref="BsaArchive"/>.
/// </summary>
public sealed record BsaEntry( BsaArchive Archive, string Path, long Offset, int Size, bool Compressed )
{
	public byte[] Read() => Archive.Read( this, int.MaxValue );

	/// <summary>The first part of the file, without reading the rest of it.</summary>
	public byte[] ReadStart( int length ) => Archive.Read( this, length );
}

/// <summary>
/// A version 105 BSA archive, as used by Skyrim Special Edition.
/// </summary>
public sealed class BsaArchive : IDisposable
{
	const uint Magic = 0x00415342; // "BSA\0"
	const uint Version = 105;

	const uint FlagDirectoryNames = 1 << 0;
	const uint FlagFileNames = 1 << 1;
	const uint FlagCompressed = 1 << 2;
	const uint FlagEmbeddedNames = 1 << 8;

	const uint SizeToggleCompression = 1u << 30;
	const uint SizeMask = SizeToggleCompression - 1;

	readonly Stream stream;
	readonly uint flags;

	public IReadOnlyList<BsaEntry> Entries { get; }

	public BsaArchive( Stream stream )
	{
		this.stream = stream;

		using var reader = new BinaryReader( stream, Encoding.Latin1, true );
		if ( reader.ReadUInt32() != Magic )
			throw new InvalidDataException( "Not a BSA archive." );
		var version = reader.ReadUInt32();
		if ( version != Version )
			throw new InvalidDataException( $"Unsupported BSA version {version}." );

		var directoryOffset = reader.ReadUInt32();
		flags = reader.ReadUInt32();
		int directoryCount = reader.ReadInt32();
		int fileCount = reader.ReadInt32();
		reader.ReadUInt32(); // directory names length
		int fileNamesLength = reader.ReadInt32();
		if ( (flags & FlagDirectoryNames) == 0 || (flags & FlagFileNames) == 0 )
			throw new InvalidDataException( "BSA archive has no file names." );

		stream.Position = directoryOffset;
		var fileCounts = new int[directoryCount];
		for ( int i = 0; i < directoryCount; i++ )
		{
			reader.ReadUInt64(); // name hash
			fileCounts[i] = reader.ReadInt32();
			reader.ReadUInt32(); // padding
			reader.ReadUInt64(); // offset, but the directories are stored in order
		}

		var records = new (string Directory, uint Size, uint Offset)[fileCount];
		int index = 0;
		foreach ( var count in fileCounts )
		{
			var directory = Encoding.Latin1.GetString( reader.ReadBytes( reader.ReadByte() ) ).TrimEnd( '\0' );
			for ( int i = 0; i < count; i++ )
			{
				reader.ReadUInt64(); // name hash
				records[index++] = (directory, reader.ReadUInt32(), reader.ReadUInt32());
			}
		}

		var names = Encoding.Latin1.GetString( reader.ReadBytes( fileNamesLength ) ).Split( '\0' );
		var entries = new BsaEntry[fileCount];
		for ( int i = 0; i < fileCount; i++ )
		{
			var (directory, size, offset) = records[i];
			var path = $"{directory}/{names[i]}".Replace( '\\', '/' ).ToLowerInvariant();
			bool compressed = (flags & FlagCompressed) != 0 ^ (size & SizeToggleCompression) != 0;
			entries[i] = new BsaEntry( this, path, offset, (int)(size & SizeMask), compressed );
		}
		Entries = entries;
	}

	internal byte[] Read( BsaEntry entry, int length )
	{
		// A partial read leaves room for the embedded name and the compression's overhead.
		var stored = new byte[(int)Math.Min( entry.Size, length + 1024L )];
		lock ( stream )
		{
			stream.Position = entry.Offset;
			stream.ReadExactly( stored );
		}

		var data = stored.AsSpan();
		if ( (flags & FlagEmbeddedNames) != 0 )
			data = data[(1 + data[0])..];
		if ( !entry.Compressed )
			return data[..Math.Min( data.Length, length )].ToArray();

		uint size = BinaryPrimitives.ReadUInt32LittleEndian( data );
		bool partial = size > length;
		var output = new byte[partial ? length : checked((int)size)];
		int written = Lz4.DecodeFrame( data[4..], output );
		if ( written < output.Length )
		{
			if ( !partial )
				throw new InvalidDataException( $"{entry.Path} is truncated." );
			Array.Resize( ref output, written );
		}
		return output;
	}

	public void Dispose() => stream.Dispose();
}
