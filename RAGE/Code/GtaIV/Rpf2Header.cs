using System;
using System.IO;

namespace Gta4SBoxCompatibility.Mounting;

/// <summary>
/// Validates the fixed RPF2 header and bounds without extracting or persisting data.
/// Encrypted TOC decoding and entry traversal are separate steps.
/// </summary>
internal static class Rpf2Header
{
	private const uint Magic = 0x32465052;
	private const int TocOffset = 0x800;
	private const int EntrySize = 16;
	private const uint MaxEntryCount = 1_000_000;
	private const uint MaxTocBytes = 512 * 1024 * 1024;

	public static Rpf2ArchiveInfo Read( Stream stream )
	{
		if ( stream is null || !stream.CanRead || !stream.CanSeek )
			throw new Gta4ArchiveFormatException( "RPF2 stream must be readable and seekable" );
		if ( stream.Length < TocOffset )
			throw new Gta4ArchiveFormatException( "RPF2 archive is shorter than its header region" );

		stream.Position = 0;
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, leaveOpen: true );
		if ( reader.ReadUInt32() != Magic )
			throw new Gta4ArchiveFormatException( "archive is not RPF2" );

		var tocBytes = reader.ReadUInt32();
		var entryCount = reader.ReadUInt32();
		_ = reader.ReadUInt32(); // Format-specific/reserved value.
		var tocEncryptionTag = reader.ReadUInt32();
		var fileEncryptionTag = stream.Length >= 24 ? reader.ReadUInt32() : 0;

		if ( tocBytes > MaxTocBytes || entryCount > MaxEntryCount )
			throw new Gta4ArchiveFormatException( "RPF2 TOC exceeds safe limits" );

		var entriesBytes = checked( (long)entryCount * EntrySize );
		if ( entriesBytes > tocBytes )
			throw new Gta4ArchiveFormatException( "RPF2 TOC is smaller than its entry table" );
		if ( TocOffset + (long)tocBytes > stream.Length )
			throw new Gta4ArchiveFormatException( "RPF2 TOC points outside the archive" );

		return new Rpf2ArchiveInfo( tocBytes, entryCount, tocEncryptionTag, fileEncryptionTag, TocOffset, checked( (int)entriesBytes ), checked( (int)( tocBytes - entriesBytes ) ) );
	}
}

internal readonly record struct Rpf2ArchiveInfo(
	uint TocBytes,
	uint EntryCount,
	uint TocEncryptionTag,
	uint FileEncryptionTag,
	int TocOffset,
	int EntryTableBytes,
	int NameTableBytes )
{
	public bool IsTocEncrypted => TocEncryptionTag != 0;
	public bool AreFilesEncrypted => FileEncryptionTag != 0;
}
