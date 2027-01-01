using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Source1.Vtmb;

/// <summary>
/// A Bloodlines <c>packNNN.vpk</c>. This predates Valve's VPK format: file data starts at offset 0,
/// a flat directory follows it, and a 9-byte footer <c>{u32 count, u32 directory offset, u8 flag}</c>
/// ends the file. Each pack is self-contained.
/// </summary>
internal sealed class VpkArchive : Source1.IContentArchive
{
	private const int FooterSize = 9;
	private const int MaxNameLength = 1024;

	private readonly Source1.ArchiveFile _archive;
	private readonly Dictionary<string, (uint Offset, uint Length)> _files = new( StringComparer.OrdinalIgnoreCase );
	private int _disposed;

	public VpkArchive( BaseFileSystem fileSystem, string path )
	{
		ArgumentException.ThrowIfNullOrWhiteSpace( path );
		_archive = new ArchiveFile( fileSystem, path );
		try
		{
			ReadDirectory();
		}
		catch
		{
			_archive.Release();
			throw;
		}
	}

	private void ReadDirectory()
	{
		var length = _archive.Length;
		if ( length < FooterSize )
			throw new InvalidDataException( "Pack is smaller than its footer." );

		using var stream = _archive.OpenRead( 0, length );
		Span<byte> footer = stackalloc byte[FooterSize];
		stream.Position = length - FooterSize;
		stream.ReadExactly( footer );
		var count = BinaryPrimitives.ReadUInt32LittleEndian( footer );
		var directory = BinaryPrimitives.ReadUInt32LittleEndian( footer[4..] );
		// pack010 holds save-game templates in a different layout and flags itself with 1.
		if ( footer[8] != 0 )
			throw new NotSupportedException( $"Unsupported pack layout flag {footer[8]}." );
		if ( count == 0 )
			return;
		if ( directory > length - FooterSize )
			throw new InvalidDataException( "Pack directory offset is outside the file." );

		var table = new byte[length - FooterSize - directory];
		stream.Position = directory;
		stream.ReadExactly( table );
		var position = 0;
		for ( var i = 0u; i < count; i++ )
		{
			if ( table.Length - position < 4 )
				throw new InvalidDataException( "Truncated pack directory." );
			var nameLength = BinaryPrimitives.ReadInt32LittleEndian( table.AsSpan( position ) );
			position += 4;
			if ( nameLength <= 0 || nameLength > MaxNameLength || table.Length - position < nameLength + 8 )
				throw new InvalidDataException( "Invalid pack directory entry." );
			var name = Encoding.Latin1.GetString( table, position, nameLength ).Replace( '\\', '/' ).TrimStart( '/' );
			position += nameLength;
			var offset = BinaryPrimitives.ReadUInt32LittleEndian( table.AsSpan( position ) );
			var size = BinaryPrimitives.ReadUInt32LittleEndian( table.AsSpan( position + 4 ) );
			position += 8;
			if ( offset > directory || size > directory - offset )
				throw new InvalidDataException( $"Pack entry '{name}' extends beyond the file data." );
			ValidatePath( name );
			_files[name] = (offset, size);
		}
	}

	private static void ValidatePath( string path )
	{
		foreach ( var range in path.AsSpan().Split( '/' ) )
		{
			var part = path.AsSpan()[range];
			if ( part.IsEmpty || part.SequenceEqual( "." ) || part.SequenceEqual( ".." ) || part.Contains( ':' ) )
				throw new InvalidDataException( $"Invalid pack entry path '{path}'." );
		}
	}

	public IEnumerable<string> GetFilePaths() => _files.Keys;

	public Stream OpenFile( string path )
	{
		ObjectDisposedException.ThrowIf( _disposed != 0, this );
		if ( !_files.TryGetValue( path.Replace( '\\', '/' ), out var entry ) )
			throw new FileNotFoundException( $"Could not find file '{path}' in pack.", path );
		return _archive.OpenRead( entry.Offset, entry.Length );
	}

	public void Dispose()
	{
		if ( System.Threading.Interlocked.Exchange( ref _disposed, 1 ) == 0 )
			_archive.Release();
	}
}
