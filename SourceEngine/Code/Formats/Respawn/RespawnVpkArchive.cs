using System;
using System.Buffers.Binary;
using System.Text;
using System.Threading;
using Compression.Lzham;

namespace Source1;

/// <summary>
/// Titanfall 2 VPK (directory version 2.3). Entries are split into LZHAM-compressed parts, and the
/// localized directory file ("englishclient_*_dir.vpk") shares unlocalized data archives ("client_*_000.vpk").
/// </summary>
internal sealed class RespawnVpkArchive : IContentArchive
{
	private const uint Signature = 0x55aa1234;
	private const uint Version = 0x00030002;

	private readonly record struct Part( ushort Archive, long Offset, long Length, long Size );
	private readonly record struct Entry( Part[] Parts, ReadOnlyMemory<byte> Preload )
	{
		public long Size
		{
			get
			{
				var size = (long)Preload.Length;
				foreach ( var part in Parts ) size += part.Size;
				return size;
			}
		}
	}

	private readonly BaseFileSystem _fileSystem;
	private readonly Dictionary<string, Entry> _files = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<ushort, ArchiveFile> _archives = [];
	private readonly object _lock = new();
	private readonly string _archiveFormat;
	private bool _disposed;

	public static bool IsRespawnDirectory( BaseFileSystem fileSystem, string path )
	{
		if ( !path.EndsWith( "_dir.vpk", StringComparison.OrdinalIgnoreCase ) )
			return false;
		using var stream = fileSystem.OpenRead( path );
		Span<byte> header = stackalloc byte[8];
		return stream.Read( header ) == 8 && BinaryPrimitives.ReadUInt32LittleEndian( header ) == Signature
			&& BinaryPrimitives.ReadUInt32LittleEndian( header[4..] ) == Version;
	}

	public RespawnVpkArchive( BaseFileSystem fileSystem, string directoryPath )
	{
		_fileSystem = fileSystem;
		var slash = directoryPath.LastIndexOf( '/' );
		var folder = slash < 0 ? "" : directoryPath[..(slash + 1)];
		var name = directoryPath[(slash + 1)..];
		var language = name.IndexOf( "client_", StringComparison.OrdinalIgnoreCase );
		if ( language < 0 ) language = name.IndexOf( "server_", StringComparison.OrdinalIgnoreCase );
		name = name[Math.Max( language, 0 )..^"_dir.vpk".Length];
		_archiveFormat = folder + name + "_{0:000}.vpk";

		byte[] data;
		using ( var stream = fileSystem.OpenRead( directoryPath ) )
		{
			data = new byte[stream.Length];
			stream.ReadExactly( data );
		}
		if ( data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian( data ) != Signature
			|| BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 4 ) ) != Version )
			throw new InvalidDataException( $"{directoryPath}: not a Respawn VPK directory." );
		var treeSize = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( 8 ) );
		if ( 16L + treeSize > data.Length )
			throw new InvalidDataException( $"{directoryPath}: directory tree extends beyond the file." );
		ReadTree( data.AsMemory( 16, (int)treeSize ) );
		AliasDepotPaths();
	}

	/// <summary>
	/// Map packs carry one copy per build ("depot/r2dlc11/game/r2/maps/x.bsp"); expose the newest at its game path.
	/// </summary>
	private void AliasDepotPaths()
	{
		static int Rank( string build ) => build.StartsWith( "r2dlc", StringComparison.OrdinalIgnoreCase )
			&& int.TryParse( build.AsSpan( 5 ), out var dlc ) ? dlc + 2 : build.Equals( "r2staging", StringComparison.OrdinalIgnoreCase ) ? 1 : 0;

		var best = new Dictionary<string, (int Rank, Entry Entry)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (path, entry) in _files )
		{
			if ( !path.StartsWith( "depot/", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var game = path.IndexOf( "/game/r2/", StringComparison.OrdinalIgnoreCase );
			if ( game < 0 )
				continue;
			var rank = Rank( path[6..path.IndexOf( '/', 6 )] );
			var alias = path[(game + "/game/r2/".Length)..];
			if ( !best.TryGetValue( alias, out var current ) || rank > current.Rank )
				best[alias] = (rank, entry);
		}
		foreach ( var (alias, value) in best )
			_files.TryAdd( alias, value.Entry );
		foreach ( var path in _files.Keys.Where( path => path.StartsWith( "depot/", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
			_files.Remove( path );
	}

	private void ReadTree( ReadOnlyMemory<byte> tree )
	{
		var span = tree.Span;
		var position = 0;
		string ReadString( ReadOnlySpan<byte> data )
		{
			var length = data[position..].IndexOf( (byte)0 );
			if ( length < 0 ) throw new InvalidDataException( "Unterminated string in Respawn VPK tree." );
			var value = Encoding.UTF8.GetString( data.Slice( position, length ) );
			position += length + 1;
			return value;
		}

		var parts = new List<Part>();
		while ( ReadString( span ) is { Length: > 0 } extension )
		{
			var suffix = extension == " " ? "" : "." + extension;
			while ( ReadString( span ) is { Length: > 0 } directory )
			{
				var prefix = directory == " " ? "" : directory.Replace( '\\', '/' ).Trim( '/' ) + "/";
				while ( ReadString( span ) is { Length: > 0 } file )
				{
					var preloadSize = BinaryPrimitives.ReadUInt16LittleEndian( span[(position + 4)..] );
					position += 6;
					parts.Clear();
					while ( true )
					{
						var archive = BinaryPrimitives.ReadUInt16LittleEndian( span[position..] );
						position += 2;
						if ( archive == 0xffff ) break;
						var part = span.Slice( position, 30 );
						position += 30;
						parts.Add( new( archive, (long)BinaryPrimitives.ReadUInt64LittleEndian( part[6..] ),
							(long)BinaryPrimitives.ReadUInt64LittleEndian( part[14..] ),
							(long)BinaryPrimitives.ReadUInt64LittleEndian( part[22..] ) ) );
					}
					var preload = tree.Slice( position, preloadSize );
					position += preloadSize;
					_files[prefix + file + suffix] = new( parts.ToArray(), preload );
				}
			}
		}
	}

	public IEnumerable<string> GetFilePaths() => _files.Keys;

	public Stream OpenFile( string path )
	{
		if ( !_files.TryGetValue( path.Replace( '\\', '/' ), out var entry ) )
			throw new FileNotFoundException( $"Could not find file '{path}' in Respawn VPK archive.", path );
		if ( entry.Parts.Length == 0 )
			return ArchiveFile.OpenPreload( entry.Preload );
		if ( entry.Parts is [{ } single] && single.Length == single.Size )
			return Archive( single.Archive ).OpenRead( single.Offset, single.Length, entry.Preload );

		var bytes = new byte[checked((int)entry.Size)];
		entry.Preload.Span.CopyTo( bytes );
		var parts = entry.Parts;
		var starts = new int[parts.Length];
		for ( int i = 0, at = entry.Preload.Length; i < parts.Length; at += (int)parts[i].Size, i++ )
			starts[i] = at;
		void Read( int i )
		{
			var part = parts[i];
			var destination = bytes.AsSpan( starts[i], (int)part.Size );
			using var stream = Archive( part.Archive ).OpenRead( part.Offset, part.Length );
			if ( part.Length == part.Size )
			{
				stream.ReadExactly( destination );
				return;
			}
			var compressed = new byte[part.Length];
			stream.ReadExactly( compressed );
			var status = LzhamDecompress.DecompressMemory( new LzhamParameters( 20 ), compressed, destination, out _ );
			if ( status != LzhamDecompressStatus.Success )
				throw new InvalidDataException( $"{path}: LZHAM decompression failed ({status})." );
		}

		if ( parts.Length == 1 )
		{
			Read( 0 );
			return new MemoryStream( bytes, 0, bytes.Length, writable: false, publiclyVisible: true );
		}
		// The parts are compressed on their own (about a megabyte each), so they're decompressed side by side: workers take
		// them as they come free and this thread takes its share, only waiting on parts already being decompressed.
		int next = -1, unfinished = parts.Length;
		Exception failure = null;
		using var finished = new SemaphoreSlim( 0 );
		void Work()
		{
			for ( int i; (i = Interlocked.Increment( ref next )) < parts.Length; )
			{
				try { Read( i ); }
				catch ( Exception e ) { Interlocked.CompareExchange( ref failure, e, null ); }
				if ( Interlocked.Decrement( ref unfinished ) == 0 )
					finished.Release();
			}
		}
		for ( var helper = Math.Min( parts.Length - 1, Helpers ); helper > 0; helper-- )
			_ = GameTask.RunInThreadAsync( Work );
		Work();
		finished.Wait();
		if ( failure is not null )
			throw failure;
		return new MemoryStream( bytes, 0, bytes.Length, writable: false, publiclyVisible: true );
	}

	/// <summary>Workers decompressing one file's parts alongside the thread that opened it.</summary>
	private const int Helpers = 7;

	private ArchiveFile Archive( ushort index )
	{
		lock ( _lock )
		{
			ObjectDisposedException.ThrowIf( _disposed, this );
			if ( !_archives.TryGetValue( index, out var archive ) )
				_archives.Add( index, archive = new ArchiveFile( _fileSystem, string.Format( _archiveFormat, index ) ) );
			return archive;
		}
	}

	public void Dispose()
	{
		lock ( _lock )
		{
			if ( _disposed ) return;
			_disposed = true;
			foreach ( var archive in _archives.Values )
				archive.Release();
			_archives.Clear();
		}
	}
}
