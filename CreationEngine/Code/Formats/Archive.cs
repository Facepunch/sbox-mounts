using System.Buffers.Binary;

namespace CreationEngine.Formats;

/// <summary>
/// The game's files, by normalized path.
/// </summary>
public interface IGameFiles
{
	bool HasFile( string path );
	byte[] ReadFile( string path );
}

/// <summary>
/// A file inside an <see cref="Archive"/>.
/// </summary>
/// <param name="Path">Its normalized path.</param>
/// <param name="Offset">Where it is in the archive.</param>
public abstract record ArchiveEntry( string Path, long Offset )
{
	public abstract byte[] Read();

	/// <summary>The first part of the file, without reading the rest of it.</summary>
	public abstract byte[] ReadStart( int length );
}

/// <summary>
/// A file that holds many of the game's files.
/// </summary>
public abstract class Archive( Stream stream ) : IDisposable
{
	public IReadOnlyList<ArchiveEntry> Entries { get; protected set; } = [];

	/// <summary>
	/// Open an archive of any kind that's known, going by how it starts.
	/// </summary>
	public static Archive Open( Stream stream )
	{
		Span<byte> start = stackalloc byte[4];
		stream.ReadExactly( start );
		stream.Position = 0;

		uint magic = BinaryPrimitives.ReadUInt32LittleEndian( start );
		return magic switch
		{
			BsaArchive.Magic => new BsaArchive( stream ),
			_ => throw new InvalidDataException( $"Unknown archive type {magic:x8}." )
		};
	}

	/// <summary>Safe to call from any thread.</summary>
	protected byte[] ReadAt( long offset, int length )
	{
		var data = new byte[length];
		lock ( stream )
		{
			stream.Position = offset;
			stream.ReadExactly( data );
		}
		return data;
	}

	public void Dispose() => stream.Dispose();
}
