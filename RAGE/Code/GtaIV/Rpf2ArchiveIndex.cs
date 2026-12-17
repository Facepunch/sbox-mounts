using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Gta4SBoxCompatibility.Mounting;

/// <summary>Indexes a GTA IV RPF2 archive without extracting its entries.</summary>
internal static class Rpf2ArchiveIndexReader
{
	private const int EntrySize = 16;
	private const int MaxDecodedTocBytes = 64 * 1024 * 1024;
	private const int MaxNameBytes = 4096;
	private const uint DirectoryFlag = 0x80000000;
	private const uint ResourceFlag = 0x80000000;
	private const uint CompressedFlag = 0x40000000;
	private const uint DirectoryIndexMask = 0x7fffffff;
	private const uint ChildCountMask = 0x3fffffff;
	private const uint BinaryStoredSizeMask = 0x00ffffff;
	private const uint ResourceOffsetMask = 0x7fffff00;
	private const long MaxEntryBytes = 128 * 1024 * 1024;
	private static readonly Encoding NameEncoding = Encoding.Latin1;

	public static Rpf2ArchiveIndex Read( Stream archive, Stream executable )
	{
		var info = Rpf2Header.Read( archive );
		if ( info.TocBytes > MaxDecodedTocBytes )
			throw new Gta4ArchiveFormatException( "RPF2 TOC is too large for safe in-memory indexing" );

		var toc = new byte[checked( (int)info.TocBytes )];
		try
		{
			archive.Position = info.TocOffset;
			archive.ReadExactly( toc );

			string keyBuild = null;
			if ( info.IsTocEncrypted )
			{
				using var key = Gta4ExecutableKeyResolver.ReadFrom( executable );
				keyBuild = key.Build;
				var plaintext = DecryptRepeatedAesEcb( toc, key.Bytes );
				CryptographicOperations.ZeroMemory( toc );
				toc = plaintext;
			}

			return Parse( toc, info, keyBuild, archive.Length );
		}
		finally
		{
			CryptographicOperations.ZeroMemory( toc );
		}
	}

	public static byte[] DecryptRepeatedAesEcb( byte[] encrypted, byte[] key )
	{
		if ( encrypted.Length == 0 || encrypted.Length % 16 != 0 )
			throw new Gta4ArchiveFormatException( "Encrypted RPF2 data is not a whole AES block count" );
		if ( key is null || key.Length != 32 )
			throw new Gta4ArchiveFormatException( "GTA IV archive key has an unexpected length" );

		var first = new byte[encrypted.Length];
		var second = new byte[encrypted.Length];
		try
		{
			using var aes = Aes.Create();
			aes.KeySize = 256;
			aes.Mode = CipherMode.ECB;
			aes.Padding = PaddingMode.None;
			aes.Key = key;
			using var decryptor = aes.CreateDecryptor();

			var source = encrypted;
			var destination = first;
			for ( var round = 0; round < 16; round++ )
			{
				var written = decryptor.TransformBlock( source, 0, source.Length, destination, 0 );
				if ( written != source.Length )
					throw new Gta4ArchiveFormatException( "AES returned a short RPF2 block" );

				source = destination;
				destination = ReferenceEquals( destination, first ) ? second : first;
			}

			return (byte[])source.Clone();
		}
		finally
		{
			CryptographicOperations.ZeroMemory( first );
			CryptographicOperations.ZeroMemory( second );
		}
	}

	public static byte[] ReadPayload( Stream archive, Rpf2ArchiveIndex index, Rpf2Entry entry, Stream executable )
	{
		if ( archive is null || !archive.CanRead || !archive.CanSeek || index is null || entry is null || entry.IsDirectory )
			throw new Gta4ArchiveFormatException( "RPF2 entry reader requires a readable archive and file entry" );
		if ( entry.DataOffset < 0 || entry.StoredSize < 0 || entry.StoredSize > MaxEntryBytes || entry.LogicalSize < 0 || entry.LogicalSize > MaxEntryBytes || entry.DataOffset > archive.Length - entry.StoredSize )
			throw new Gta4ArchiveFormatException( "RPF2 entry points outside the source archive or exceeds the read limit" );

		archive.Position = entry.DataOffset;
		var stored = new byte[checked( (int)entry.StoredSize )];
		archive.ReadExactly( stored );

		if ( index.Header.AreFilesEncrypted )
		{
			using var key = Gta4ExecutableKeyResolver.ReadFrom( executable );
			var plaintext = DecryptRepeatedAesEcb( stored, key.Bytes );
			CryptographicOperations.ZeroMemory( stored );
			stored = plaintext;
		}

		if ( entry.IsResource || !entry.IsCompressed )
		{
			if ( stored.Length != entry.LogicalSize )
				throw new Gta4ArchiveFormatException( "RPF2 entry length does not match its declared size" );
			return stored;
		}

		using var input = new MemoryStream( stored, writable: false );
		using var deflate = new DeflateStream( input, CompressionMode.Decompress, leaveOpen: false );
		using var output = new MemoryStream( checked( (int)entry.LogicalSize ) );
		var buffer = new byte[81920];
		while ( true )
		{
			var read = deflate.Read( buffer, 0, buffer.Length );
			if ( read == 0 )
				break;
			if ( output.Length + read > entry.LogicalSize )
				throw new Gta4ArchiveFormatException( "RPF2 entry decompressed beyond its declared size" );
			output.Write( buffer, 0, read );
		}

		if ( output.Length != entry.LogicalSize )
			throw new Gta4ArchiveFormatException( "RPF2 entry decompressed to an unexpected size" );
		return output.ToArray();
	}

	private static Rpf2ArchiveIndex Parse( byte[] toc, Rpf2ArchiveInfo info, string keyBuild, long archiveLength )
	{
		var entryBytes = checked( (int)info.EntryTableBytes );
		var namesLength = toc.Length - entryBytes;
		if ( info.EntryCount == 0 || namesLength <= 0 )
			throw new Gta4ArchiveFormatException( "RPF2 TOC is missing entries or its name table" );

		var entries = new Rpf2Entry[checked( (int)info.EntryCount )];
		for ( var i = 0; i < entries.Length; i++ )
		{
			var position = checked( i * EntrySize );
			var nameOffset = ReadUInt32( toc, position );
			var name = ReadName( toc, entryBytes, namesLength, nameOffset, i );
			var sizeOrChildCount = ReadUInt32( toc, position + 4 );
			var offsetOrIndex = ReadUInt32( toc, position + 8 );
			var flags = ReadUInt32( toc, position + 12 );

			if ( ( offsetOrIndex & DirectoryFlag ) != 0 )
			{
				var firstChild = offsetOrIndex & DirectoryIndexMask;
				var childCount = flags & ChildCountMask;
				if ( firstChild > entries.Length || (ulong)firstChild + childCount > (ulong)entries.Length )
					throw new Gta4ArchiveFormatException( $"RPF2 directory entry {i} points outside the entry table" );

				entries[i] = Rpf2Entry.Directory( i, name, firstChild, childCount );
				continue;
			}

			var isResource = ( flags & ResourceFlag ) != 0;
			var isCompressed = !isResource && ( flags & CompressedFlag ) != 0;
			long dataOffset;
			long storedSize;
			long logicalSize;
			byte resourceType = 0;
			uint resourceFlags = 0;

			if ( isResource )
			{
				dataOffset = offsetOrIndex & ResourceOffsetMask;
				storedSize = sizeOrChildCount;
				logicalSize = storedSize;
				resourceType = (byte)( offsetOrIndex & 0xff );
				resourceFlags = flags & ChildCountMask;
			}
			else
			{
				dataOffset = offsetOrIndex & DirectoryIndexMask;
				logicalSize = sizeOrChildCount;
				storedSize = isCompressed ? flags & BinaryStoredSizeMask : logicalSize;
			}

			if ( storedSize < 0 || storedSize > MaxEntryBytes || logicalSize < 0 || logicalSize > MaxEntryBytes )
				throw new Gta4ArchiveFormatException( $"RPF2 entry {i} exceeds the supported per-entry size limit" );
			if ( storedSize != 0 && ( dataOffset < (long)info.TocOffset + info.TocBytes || dataOffset > archiveLength - storedSize ) )
				throw new Gta4ArchiveFormatException( $"RPF2 entry {i} points outside the data region" );
			entries[i] = Rpf2Entry.File( i, name, dataOffset, storedSize, logicalSize, isResource, isCompressed, resourceType, resourceFlags );
		}

		if ( !entries[0].IsDirectory )
			throw new Gta4ArchiveFormatException( "RPF2 root entry is not a directory" );

		AssignPaths( entries );
		return new Rpf2ArchiveIndex( info, entries, keyBuild );
	}

	private static string ReadName( byte[] toc, int entryBytes, int namesLength, uint nameOffset, int entryIndex )
	{
		if ( nameOffset >= namesLength )
			throw new Gta4ArchiveFormatException( $"RPF2 entry {entryIndex} has an invalid name-table offset" );

		var start = checked( entryBytes + (int)nameOffset );
		var end = Array.IndexOf( toc, (byte)0, start );
		if ( end < start || end - start > MaxNameBytes )
			throw new Gta4ArchiveFormatException( $"RPF2 entry {entryIndex} has an unterminated or overlong name" );

		var name = NameEncoding.GetString( toc, start, end - start );
		if ( entryIndex == 0 )
			return name;
		if ( name.Length == 0 || name is "." or ".." || name.IndexOfAny( new[] { '/', '\\', ':', '\0' } ) >= 0 )
			throw new Gta4ArchiveFormatException( $"RPF2 entry {entryIndex} has an unsafe path component" );
		return name;
	}

	private static void AssignPaths( Rpf2Entry[] entries )
	{
		var parent = new int[entries.Length];
		Array.Fill( parent, -1 );
		for ( var directoryIndex = 0; directoryIndex < entries.Length; directoryIndex++ )
		{
			var directory = entries[directoryIndex];
			if ( !directory.IsDirectory )
				continue;

			var end = (ulong)directory.FirstChild + directory.ChildCount;
			for ( var child = checked( (int)directory.FirstChild ); child < (int)end; child++ )
			{
				if ( child == directoryIndex )
					throw new Gta4ArchiveFormatException( $"RPF2 directory entry {directoryIndex} contains itself" );

				var previous = parent[child];
				if ( previous < 0 || directory.ChildCount < entries[previous].ChildCount )
					parent[child] = directoryIndex;
				else if ( directory.ChildCount == entries[previous].ChildCount && directoryIndex != previous )
					throw new Gta4ArchiveFormatException( $"RPF2 entry {child} has ambiguous directory ownership" );
			}
		}

		if ( entries[0].ChildCount > 0 && entries[0].FirstChild != 1 )
			throw new Gta4ArchiveFormatException( "RPF2 root has an unexpected first-child index" );

		entries[0].Path = string.Empty;
		var depth = new byte[entries.Length];
		for ( var i = 1; i < entries.Length; i++ )
		{
			var parentIndex = parent[i];
			if ( parentIndex < 0 )
				throw new Gta4ArchiveFormatException( $"RPF2 entry {i} is not reachable from the root directory" );
			entries[i].ParentIndex = parentIndex;
		}

		for ( var i = 1; i < entries.Length; i++ )
			entries[i].Path = BuildPath( i, entries, depth );
	}

	private static string BuildPath( int entryIndex, Rpf2Entry[] entries, byte[] depth )
	{
		if ( entries[entryIndex].Path is not null )
			return entries[entryIndex].Path;
		if ( depth[entryIndex] != 0 )
			throw new Gta4ArchiveFormatException( "RPF2 directory graph contains a cycle" );

		depth[entryIndex] = 1;
		var parentIndex = entries[entryIndex].ParentIndex;
		if ( parentIndex < 0 || parentIndex >= entries.Length )
			throw new Gta4ArchiveFormatException( $"RPF2 entry {entryIndex} has an invalid parent" );
		var parentPath = BuildPath( parentIndex, entries, depth );
		depth[entryIndex] = 0;
		var path = parentIndex == 0 ? entries[entryIndex].Name : $"{parentPath}/{entries[entryIndex].Name}";
		entries[entryIndex].Path = path;
		return path;
	}

	private static uint ReadUInt32( byte[] bytes, int offset ) =>
		(uint)( bytes[offset] | ( bytes[offset + 1] << 8 ) | ( bytes[offset + 2] << 16 ) | ( bytes[offset + 3] << 24 ) );
}

internal sealed class Rpf2ArchiveIndex
{
	public Rpf2ArchiveInfo Header { get; }
	public IReadOnlyList<Rpf2Entry> Entries { get; }
	public IEnumerable<Rpf2Entry> Files => Entries.Where( entry => !entry.IsDirectory );
	public string KeyBuild { get; }

	public Rpf2ArchiveIndex( Rpf2ArchiveInfo header, IReadOnlyList<Rpf2Entry> entries, string keyBuild )
	{
		Header = header;
		Entries = entries;
		KeyBuild = keyBuild;
	}
}

internal sealed class Rpf2Entry
{
	public int Index { get; }
	public string Name { get; }
	public string Path { get; set; }
	public int ParentIndex { get; set; } = -1;
	public bool IsDirectory { get; }
	public uint FirstChild { get; }
	public uint ChildCount { get; }
	public long DataOffset { get; }
	public long StoredSize { get; }
	public long LogicalSize { get; }
	public bool IsResource { get; }
	public bool IsCompressed { get; }
	public byte ResourceType { get; }
	public uint ResourceFlags { get; }

	private Rpf2Entry( int index, string name, bool isDirectory, uint firstChild, uint childCount, long dataOffset, long storedSize, long logicalSize, bool isResource, bool isCompressed, byte resourceType, uint resourceFlags )
	{
		Index = index;
		Name = name;
		IsDirectory = isDirectory;
		FirstChild = firstChild;
		ChildCount = childCount;
		DataOffset = dataOffset;
		StoredSize = storedSize;
		LogicalSize = logicalSize;
		IsResource = isResource;
		IsCompressed = isCompressed;
		ResourceType = resourceType;
		ResourceFlags = resourceFlags;
	}

	public static Rpf2Entry Directory( int index, string name, uint firstChild, uint childCount ) => new( index, name, true, firstChild, childCount, 0, 0, 0, false, false, 0, 0 );
	public static Rpf2Entry File( int index, string name, long dataOffset, long storedSize, long logicalSize, bool isResource, bool isCompressed, byte resourceType, uint resourceFlags ) => new( index, name, false, 0, 0, dataOffset, storedSize, logicalSize, isResource, isCompressed, resourceType, resourceFlags );
}
