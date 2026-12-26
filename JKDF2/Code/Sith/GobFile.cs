using System;
using System.Text;

namespace SithEngine.Sith;

/// <summary>A single file entry inside a Sith Engine .GOB archive.</summary>
public sealed class GobEntry
{
	public GobFile Archive { get; }
	public string InternalPath { get; }
	public string FileName { get; }
	public uint Offset { get; }
	public int Size { get; }

	internal GobEntry( GobFile archive, string internalPath, uint offset, int size )
	{
		Archive = archive;
		InternalPath = internalPath;
		FileName = Path.GetFileName( internalPath );
		Offset = offset;
		Size = size;
	}

	public byte[] ReadBytes() => Archive.ReadBytes( this );
}

/// <summary>Read-only, lazy-reading index of a Sith Engine .GOB archive (version 0x14).</summary>
public sealed class GobFile : IDisposable
{
	private const uint GobMagic = 0x20424F47; // "GOB "
	private const uint GobVersion = 20; // 0x14
	private const int NameFieldBytes = 128;

	private readonly Stream _stream;
	private readonly object _readLock = new();
	private readonly Dictionary<string, GobEntry> _entriesByPath = new( StringComparer.OrdinalIgnoreCase );
	private bool _disposed;

	public string Name { get; }
	public IReadOnlyList<GobEntry> Entries { get; }

	public GobFile( string name, Stream stream )
	{
		Name = name;
		_stream = stream ?? throw new ArgumentNullException( nameof( stream ) );

		if ( !_stream.CanSeek || !_stream.CanRead )
			throw new ArgumentException( "GOB stream must be readable and seekable.", nameof( stream ) );

		using var reader = new BinaryReader( _stream, Encoding.ASCII, leaveOpen: true );

		uint magic = reader.ReadUInt32();
		if ( magic != GobMagic )
			throw new InvalidDataException( $"{name}: invalid GOB magic 0x{magic:X8}." );

		uint version = reader.ReadUInt32();
		if ( version != GobVersion )
			throw new InvalidDataException( $"{name}: unsupported GOB version {version}." );

		uint entryTableOffset = reader.ReadUInt32();
		if ( entryTableOffset > _stream.Length - 4 )
			throw new InvalidDataException( $"{name}: entry table offset {entryTableOffset} is out of bounds." );

		_stream.Position = entryTableOffset;
		uint numFiles = reader.ReadUInt32();

		long maxPossibleEntries = (_stream.Length - _stream.Position) / (8 + NameFieldBytes);
		if ( numFiles > maxPossibleEntries )
			throw new InvalidDataException( $"{name}: entry count {numFiles} exceeds archive size." );

		var entries = new List<GobEntry>( (int)numFiles );
		Span<byte> nameBuffer = stackalloc byte[NameFieldBytes];

		for ( uint i = 0; i < numFiles; i++ )
		{
			uint fileOffset = reader.ReadUInt32();
			int fileSize = reader.ReadInt32();
			int bytesRead = _stream.Read( nameBuffer );
			if ( bytesRead != NameFieldBytes )
				throw new EndOfStreamException( $"{name}: unexpected EOF reading entry {i}." );

			int nullIdx = nameBuffer.IndexOf( (byte)0 );
			int nameLen = nullIdx >= 0 ? nullIdx : NameFieldBytes;
			string rawPath = Encoding.ASCII.GetString( nameBuffer[..nameLen] );
			string normalized = NormalizePath( rawPath );

			if ( string.IsNullOrEmpty( normalized ) || fileSize < 0 )
				continue;

			if ( (long)fileOffset + fileSize > _stream.Length )
				throw new InvalidDataException( $"{name}: entry '{normalized}' extends past EOF." );

			var entry = new GobEntry( this, normalized, fileOffset, fileSize );
			entries.Add( entry );
			_entriesByPath[normalized] = entry;
		}

		Entries = entries;
	}

	public bool TryGetEntry( string internalPath, out GobEntry entry )
	{
		return _entriesByPath.TryGetValue( NormalizePath( internalPath ), out entry );
	}

	public byte[] ReadBytes( GobEntry entry )
	{
		ObjectDisposedException.ThrowIf( _disposed, this );
		ArgumentNullException.ThrowIfNull( entry );

		if ( !ReferenceEquals( entry.Archive, this ) )
			throw new ArgumentException( "Entry does not belong to this archive.", nameof( entry ) );

		if ( entry.Size == 0 )
			return [];

		var data = new byte[entry.Size];
		lock ( _readLock )
		{
			ObjectDisposedException.ThrowIf( _disposed, this );
			_stream.Position = entry.Offset;

			int total = 0;
			while ( total < entry.Size )
			{
				int read = _stream.Read( data, total, entry.Size - total );
				if ( read <= 0 )
					throw new EndOfStreamException( $"{Name}: unexpected EOF reading '{entry.InternalPath}'." );
				total += read;
			}
		}

		return data;
	}

	public static string NormalizePath( string path )
	{
		if ( string.IsNullOrWhiteSpace( path ) )
			return string.Empty;

		return path.Trim().Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
	}

	public void Dispose()
	{
		lock ( _readLock )
		{
			if ( _disposed )
				return;

			_disposed = true;
			_stream.Dispose();
		}
	}
}
