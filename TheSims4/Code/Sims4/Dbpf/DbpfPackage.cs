using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace TheSims4.Dbpf;

public enum DbpfCompression : ushort
{
	Uncompressed = 0,
	Zlib = 23106,
	Internal = ushort.MaxValue,
	Streamable = 65534,
	Deleted = 65504,
}

/// <summary>One DBPF index entry. Size is on-disk (compressed) size as stored.</summary>
public readonly record struct DbpfEntry( TgiKey Key, uint Offset, uint Size, uint SizeDecompressed, DbpfCompression Compression, bool HasCompressionInfo )
{
	public bool Compressed => HasCompressionInfo && Compression != DbpfCompression.Uncompressed;
}

/// <summary>Read-only DBPF 2.x package: header + index in memory, payloads decompressed on demand.
/// Layout per the decompiled DBPFPackage/DBPFHeader (index flags, static keys, entry stride).
/// Payload reads open a fresh stream per entry via the supplied factory, so a PackageSet over
/// ~1400 game packages retains no open handles and no payload memory.</summary>
public sealed class DbpfPackage
{
	const int HeaderSize = 96;

	public string SourceName { get; }
	public IReadOnlyList<DbpfEntry> Entries { get; }
	readonly Func<DbpfEntry, byte[]> readRaw;

	DbpfPackage( string sourceName, IReadOnlyList<DbpfEntry> entries, Func<DbpfEntry, byte[]> readRaw )
	{
		SourceName = sourceName;
		Entries = entries;
		this.readRaw = readRaw;
	}

	public static DbpfPackage Open( string path )
	{
		if ( !File.Exists( path ) ) throw new FileNotFoundException( path, path );
		return Open( () => new FileStream( path, FileMode.Open, FileAccess.Read, FileShare.Read ), path );
	}

	/// <summary>Open over a stream factory (e.g. s&box BaseFileSystem.OpenRead). Each call must
	/// return a fresh seekable stream positioned anywhere; it is disposed by this package.</summary>
	public static DbpfPackage Open( Func<Stream> openStream, string sourceName )
	{
		List<DbpfEntry> entries;
		using ( var stream = openStream() ) entries = ReadIndex( stream, sourceName );
		return new DbpfPackage( sourceName, entries, entry =>
		{
			using var s = openStream();
			s.Seek( entry.Offset, SeekOrigin.Begin );
			var bytes = new byte[entry.Size];
			s.ReadExactly( bytes, 0, bytes.Length );
			return bytes;
		} );
	}

	/// <summary>Open over an in-memory/seekable stream retained for the package lifetime
	/// (caller must keep it alive and not dispose it while the package is in use).</summary>
	public static DbpfPackage Open( Stream stream, string sourceName = "" )
	{
		if ( !stream.CanSeek ) throw new ArgumentException( "DbpfPackage.Open(Stream) requires a seekable stream; use Open(Func<Stream>, string) otherwise.", nameof( stream ) );
		var entries = ReadIndex( stream, sourceName );
		return new DbpfPackage( sourceName, entries, entry =>
		{
			lock ( stream )
			{
				stream.Seek( entry.Offset, SeekOrigin.Begin );
				var bytes = new byte[entry.Size];
				stream.ReadExactly( bytes, 0, bytes.Length );
				return bytes;
			}
		} );
	}

	static List<DbpfEntry> ReadIndex( Stream stream, string sourceName )
	{
		if ( stream.Length < HeaderSize )
			throw new InvalidDataException( $"DBPF package '{sourceName}' shorter than header ({stream.Length} bytes)" );
		using var reader = new BinaryReader( stream, Encoding.ASCII, leaveOpen: true );
		if ( Encoding.ASCII.GetString( reader.ReadBytes( 4 ) ) != "DBPF" )
			throw new InvalidDataException( $"Not a DBPF package: '{sourceName}'" );
		// Header fields (22 u32 after magic) per DBPFHeader.Read.
		for ( int i = 0; i < 8; i++ ) reader.ReadUInt32(); // versions, unused, times
		uint entryCount = reader.ReadUInt32();
		reader.ReadUInt32(); // index position low (unused; high form below)
		reader.ReadUInt32(); // index size
		for ( int i = 0; i < 3; i++ ) reader.ReadUInt32();
		reader.ReadUInt32(); // unused4
		uint indexPosition = reader.ReadUInt32();
		for ( int i = 0; i < 6; i++ ) reader.ReadUInt32();

		if ( indexPosition == 0 && entryCount > 0 )
			throw new InvalidDataException( $"DBPF package '{sourceName}' has entries but no index position" );
		if ( indexPosition > stream.Length )
			throw new InvalidDataException( $"DBPF package '{sourceName}' index at {indexPosition} beyond end {stream.Length}" );

		stream.Seek( indexPosition, SeekOrigin.Begin );
		uint flags = reader.ReadUInt32();
		bool constType = ( flags & 1 ) != 0, constGroup = ( flags & 2 ) != 0, constInstanceEx = ( flags & 4 ) != 0;
		uint staticType = constType ? reader.ReadUInt32() : 0;
		uint staticGroup = constGroup ? reader.ReadUInt32() : 0;
		ulong staticInstanceHi = constInstanceEx ? reader.ReadUInt32() : 0;

		var entries = new List<DbpfEntry>( (int)Math.Min( entryCount, 1 << 20 ) );
		for ( uint i = 0; i < entryCount; i++ )
		{
			uint type = constType ? staticType : reader.ReadUInt32();
			uint group = constGroup ? staticGroup : reader.ReadUInt32();
			ulong hi = constInstanceEx ? staticInstanceHi : reader.ReadUInt32();
			uint lo = reader.ReadUInt32();
			uint offset = reader.ReadUInt32();
			uint sizeField = reader.ReadUInt32();
			uint sizeDecompressed = reader.ReadUInt32();
			bool hasInfo = ( sizeField & 0x8000_0000 ) != 0;
			DbpfCompression compression = DbpfCompression.Uncompressed;
			if ( hasInfo )
			{
				compression = (DbpfCompression)reader.ReadUInt16();
				reader.ReadUInt16(); // committed
			}
			entries.Add( new DbpfEntry( new TgiKey( type, group, ( hi << 32 ) | lo ), offset, sizeField & 0x7FFF_FFFF, sizeDecompressed, compression, hasInfo ) );
		}
		return entries;
	}

	public DbpfEntry? Find( TgiKey key )
	{
		foreach ( var e in Entries )
			if ( e.Key == key ) return e;
		return null;
	}

	public IEnumerable<DbpfEntry> FindAll( uint type ) => Entries.Where( e => e.Key.Type == type );

	public byte[] Read( DbpfEntry entry )
	{
		if ( entry.Compression == DbpfCompression.Deleted ) return Array.Empty<byte>();
		byte[] raw = readRaw( entry );
		if ( !entry.Compressed ) return raw;
		try
		{
			byte[] result = entry.Compression switch
			{
				DbpfCompression.Zlib => ZlibDecompress( raw ),
				DbpfCompression.Internal => RefPack.Decompress( raw, checked( (int)entry.SizeDecompressed ) ),
				_ => throw new InvalidDataException( $"Unrecognized compression type {(ushort)entry.Compression} in '{SourceName}'" ),
			};
			if ( result.Length != entry.SizeDecompressed )
				throw new InvalidDataException( $"Expected {entry.SizeDecompressed} bytes but decompressed {result.Length} in '{SourceName}'" );
			return result;
		}
		catch ( InvalidDataException ) { throw; }
		catch ( Exception ex ) { throw new InvalidDataException( $"Corrupt resource {entry.Key} in '{SourceName}': {ex.Message}", ex ); }
	}

	public byte[]? Read( TgiKey key ) => Find( key ) is { } e ? Read( e ) : null;

	static byte[] ZlibDecompress( byte[] data )
	{
		using var input = new MemoryStream( data );
		using var zlib = new ZLibStream( input, CompressionMode.Decompress );
		using var output = new MemoryStream();
		zlib.CopyTo( output );
		return output.ToArray();
	}
}
