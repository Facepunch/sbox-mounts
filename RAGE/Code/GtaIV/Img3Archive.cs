using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Gta4SBoxCompatibility.Mounting;

/// <summary>Read-only IMG3 index for the unencrypted GTA IV directory layout.</summary>
internal static class Img3Archive
{
	private const uint Magic = 0xA94E2A52;
	private const uint Version = 3;
	private const int HeaderSize = 20;
	private const int EntrySize = 16;
	private const int SectorSize = 2048;
	private const uint MaxEntryCount = 1_000_000;
	private const uint MaxTableSize = 512 * 1024 * 1024;

	// IMG3 resource type 0x01 stores a regular file with an exact byte size.
	// Other values describe RSC resources whose directory fields need format-aware decoding.
	public const uint GenericResourceType = 0x01;

	public static Img3Index ReadIndex( Stream stream )
	{
		using var reader = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		if ( !stream.CanRead || !stream.CanSeek )
			throw new Gta4ArchiveFormatException( "the virtual archive stream must be readable and seekable" );
		stream.Position = 0;

		if ( stream.Length < HeaderSize )
			throw new Gta4ArchiveFormatException( "file is shorter than an IMG3 header" );

		var magic = reader.ReadUInt32();
		var version = reader.ReadUInt32();
		var entryCount = reader.ReadUInt32();
		var tableSize = reader.ReadUInt32();
		var entrySize = reader.ReadUInt16();
		_ = reader.ReadUInt16(); // Unknown/reserved field.

		if ( magic != Magic )
			throw new Gta4ArchiveFormatException( "encrypted IMG3 tables are not supported yet" );
		if ( version != Version )
			throw new Gta4ArchiveFormatException( $"unexpected IMG version {version}" );
		if ( entrySize != EntrySize )
			throw new Gta4ArchiveFormatException( $"unexpected IMG3 entry size {entrySize}" );
		if ( entryCount > MaxEntryCount || tableSize > MaxTableSize )
			throw new Gta4ArchiveFormatException( "directory table exceeds safe limits" );

		var entriesBytes = checked( (long)entryCount * entrySize );
		if ( entriesBytes > tableSize || HeaderSize + (long)tableSize > stream.Length )
			throw new Gta4ArchiveFormatException( "directory table is outside the archive" );

		var rawEntries = new List<Img3Entry>( checked( (int)entryCount ) );
		for ( uint i = 0; i < entryCount; i++ )
		{
			var declaredSizeOrFlags = reader.ReadUInt32();
			var resourceType = reader.ReadUInt32();
			var offsetBlocks = reader.ReadUInt32();
			var usedBlocks = reader.ReadUInt16();
			_ = reader.ReadUInt16(); // Padding.

			var offset = checked( (long)offsetBlocks * SectorSize );
			var allocatedBytes = checked( (long)usedBlocks * SectorSize );
			var isEmptyEntry = allocatedBytes == 0 && offsetBlocks == 0;
			if ( !isEmptyEntry && ( offset < HeaderSize + (long)tableSize || offset > stream.Length || allocatedBytes > stream.Length - offset ) )
				throw new Gta4ArchiveFormatException( $"entry {i} points outside the archive" );

			rawEntries.Add( new Img3Entry( string.Empty, declaredSizeOrFlags, resourceType, offset, usedBlocks ) );
		}

		var nameBytesLength = checked( (int)( tableSize - entriesBytes ) );
		var nameBytes = reader.ReadBytes( nameBytesLength );
		if ( nameBytes.Length != nameBytesLength )
			throw new Gta4ArchiveFormatException( "truncated IMG3 name table" );

		var names = Encoding.UTF8.GetString( nameBytes ).Split( '\0' );
		if ( names.Length < rawEntries.Count )
			throw new Gta4ArchiveFormatException( "IMG3 name table has fewer names than entries" );

		var entries = new List<Img3Entry>( rawEntries.Count );
		for ( var i = 0; i < rawEntries.Count; i++ )
		{
			if ( string.IsNullOrWhiteSpace( names[i] ) )
				throw new Gta4ArchiveFormatException( $"entry {i} has an empty name" );

			var name = NormalizeEntryName( names[i] );
			var raw = rawEntries[i];
			if ( name is null )
				continue;

			if ( raw.ResourceType == GenericResourceType && raw.SizeOrFlags > int.MaxValue )
				throw new Gta4ArchiveFormatException( $"generic entry '{name}' exceeds the supported size limit" );

			var logicalSize = raw.ResourceType == GenericResourceType ? (int)raw.SizeOrFlags : 0;
			if ( raw.ResourceType == GenericResourceType && logicalSize > (long)raw.UsedBlocks * SectorSize )
				throw new Gta4ArchiveFormatException( $"generic entry '{name}' has an invalid length" );

			var rawLength = raw.ResourceType == GenericResourceType ? logicalSize : checked( (int)raw.UsedBlocks * SectorSize );
			entries.Add( raw with { Name = name, RawLength = rawLength } );
		}

		return new Img3Index( entries );
	}

	private static string NormalizeEntryName( string name )
	{
		var normalized = name.Replace( '\\', '/' );
		if ( string.IsNullOrWhiteSpace( normalized ) || normalized.StartsWith( '/' ) || normalized.Contains( ':' ) )
			return null;

		var segments = normalized.Split( '/' );
		if ( segments.Any( segment => segment is "" or "." or ".." ) )
			return null;

		return normalized;
	}
}

internal sealed record Img3Index( IReadOnlyList<Img3Entry> Entries );

internal sealed record Img3Entry( string Name, uint SizeOrFlags, uint ResourceType, long Offset, ushort UsedBlocks )
{
	public int RawLength { get; init; }
}

internal sealed class Gta4ArchiveFormatException : IOException
{
	public Gta4ArchiveFormatException( string message ) : base( message ) { }
}
