using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Sandbox.Mounting;

namespace Gta4SBoxCompatibility.Mounting;

/// <summary>
/// Source-only, read-only GTA IV mount. It exposes raw entry bytes from selected IMG3
/// and RPF2 archives as developer-only binary resources. It does not convert them into
/// native models, textures, animations, sounds, or other s&box resource types.
/// </summary>
public sealed class Gta4Mount : BaseGameMount
{
	private const int GtaIvSteamAppId = 12210;
	private const int MaxIndexedArchives = 4096;
	private const int MaxRawEntryBytes = 128 * 1024 * 1024;

	private static readonly string[] ImgSearchRoots =
	{
		"pc/anim",
		"update/pc/anim",
		"pc/models/cdimages",
		"update/pc/models/cdimages"
	};
	private static readonly string[] RpfSearchRoots =
	{
		"pc/data",
		"pc/models/cdimages",
		"update/pc/data",
		"update/pc/models/cdimages"
	};

	private readonly HashSet<string> registeredPaths = new( StringComparer.OrdinalIgnoreCase );

	public override string Ident => "gtaiv";
	public override string Title => "Grand Theft Auto IV";
	public override long? SteamAppId => GtaIvSteamAppId;

	/// <summary>A read-only virtual filesystem rooted at the user's installed game.</summary>
	public BaseFileSystem GameFiles { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		GameFiles = context.GetFileSystem( GtaIvSteamAppId );
		IsInstalled = GameFiles is { IsValid: true } && GameFiles.DirectoryExists( "pc" );
	}

	protected override Task Mount( MountContext context )
	{
		if ( !IsInstalled || GameFiles is not { IsValid: true } )
			return Task.CompletedTask;

		var indexedArchives = 0;
		var registeredEntries = 0;
		var unsupportedArchives = 0;
		var scannedRpfArchives = 0;
		var indexedRpf2Archives = 0;
		var registeredRpf2Entries = 0;

		foreach ( var archivePath in EnumerateCandidateImgs() )
		{
			if ( ++indexedArchives > MaxIndexedArchives )
			{
				Log.Warning( $"GTA IV mount: stopped after {MaxIndexedArchives} IMG archives." );
				break;
			}

			var relativeArchivePath = NormalizeRelativePath( archivePath );

			try
			{
				using var stream = GameFiles.OpenRead( relativeArchivePath, System.IO.FileMode.Open );
				var index = Img3Archive.ReadIndex( stream );
				foreach ( var entry in index.Entries )
				{
					// Expose the source bytes without claiming that an RSC entry is already
					// a usable s&box model, texture, or animation.
					if ( Gta4MountPathPolicy.IsMapOrWorldPath( entry.Name ) || Gta4MountPathPolicy.IsMapResourceName( entry.Name ) )
						continue;

					if ( entry.RawLength <= 0 || entry.RawLength > MaxRawEntryBytes )
						continue;

					var resourcePath = $"raw/{relativeArchivePath}/type-{entry.ResourceType:x2}/{entry.Name}.bin";
					if ( !registeredPaths.Add( resourcePath ) )
						continue;

					var loader = new Gta4Img3BinaryLoader( relativeArchivePath, entry.Offset, entry.RawLength );
					loader.Flags = ResourceFlags.DeveloperOnly;
					context.Add( ResourceType.Binary, resourcePath, loader );
					registeredEntries++;
				}
			}
			catch ( Gta4ArchiveFormatException ex )
			{
				unsupportedArchives++;
				Log.Warning( $"GTA IV mount: skipped '{relativeArchivePath}': {ex.Message}" );
			}
			catch ( IOException ex )
			{
				unsupportedArchives++;
				Log.Warning( $"GTA IV mount: could not read '{relativeArchivePath}': {ex.Message}" );
			}
		}

		// Read the user's executable key only for encrypted TOCs. File bodies flagged
		// as encrypted are decrypted lazily by the entry loader on access.
		foreach ( var archivePath in EnumerateCandidateRpf2() )
		{
			if ( ++scannedRpfArchives > MaxIndexedArchives )
				break;

			var relativeArchivePath = NormalizeRelativePath( archivePath );
			try
			{
				using var stream = GameFiles.OpenRead( relativeArchivePath, System.IO.FileMode.Open );
				if ( !HasRpf2Magic( stream ) )
					continue;

				var header = Rpf2Header.Read( stream );
				Rpf2ArchiveIndex index;
				if ( header.IsTocEncrypted )
				{
					using var executable = GameFiles.OpenRead( "GTAIV.exe", System.IO.FileMode.Open );
					index = Rpf2ArchiveIndexReader.Read( stream, executable );
				}
				else
				{
					index = Rpf2ArchiveIndexReader.Read( stream, executable: null );
				}

				indexedRpf2Archives++;
				var registeredInArchive = 0;
				foreach ( var entry in index.Files )
				{
					if ( Gta4MountPathPolicy.IsMapOrWorldPath( entry.Path ) || Gta4MountPathPolicy.IsMapResourceName( entry.Path ) )
						continue;
					if ( entry.StoredSize <= 0 || entry.StoredSize > MaxRawEntryBytes || entry.LogicalSize > MaxRawEntryBytes )
						continue;

					var resourcePath = $"raw/{relativeArchivePath}/{entry.Path}.bin";
					if ( !registeredPaths.Add( resourcePath ) )
						continue;

					var loader = new Gta4Rpf2BinaryLoader( relativeArchivePath, index, entry );
					loader.Flags = ResourceFlags.DeveloperOnly;
					context.Add( ResourceType.Binary, resourcePath, loader );
					registeredInArchive++;
				}
				registeredRpf2Entries += registeredInArchive;
				var encryptionNote = index.Header.AreFilesEncrypted ? " with encrypted file bodies" : "";
				if ( index.Header.IsTocEncrypted )
					Log.Info( $"GTA IV mount: decrypted and indexed RPF2 '{relativeArchivePath}' ({index.Entries.Count} entries, {registeredInArchive} file resources{encryptionNote}) using GTAIV.exe build {index.KeyBuild}. Key bytes were cleared after indexing." );
				else
					Log.Info( $"GTA IV mount: indexed plaintext RPF2 '{relativeArchivePath}' ({index.Entries.Count} entries, {registeredInArchive} file resources{encryptionNote})." );
			}
			catch ( Gta4ArchiveFormatException ex )
			{
				unsupportedArchives++;
				Log.Warning( $"GTA IV mount: skipped RPF2 '{relativeArchivePath}': {ex.Message}" );
			}
			catch ( IOException ex )
			{
				unsupportedArchives++;
				Log.Warning( $"GTA IV mount: could not inspect RPF2 '{relativeArchivePath}': {ex.Message}" );
			}
		}

		IsMounted = true;
		Log.Info( $"GTA IV mount: indexed {indexedArchives} character/animation IMG archives ({registeredEntries} raw entries) and {indexedRpf2Archives} RPF2 archives from {scannedRpfArchives} scanned RPF archives ({registeredRpf2Entries} raw entries); skipped {unsupportedArchives} unsupported archives. Payloads load on demand from the user's read-only install; native resource conversion remains pending. No game files were copied or changed." );
		return Task.CompletedTask;
	}

	private IEnumerable<string> EnumerateCandidateImgs()
	{
		var yielded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var searchRoot in ImgSearchRoots )
		{
			if ( !GameFiles.DirectoryExists( searchRoot ) )
				continue;

			IEnumerable<string> files;
			try
			{
				files = GameFiles.FindFile( searchRoot, "*.img", recursive: true ).ToArray();
			}
			catch ( Exception ex ) when ( ex is UnauthorizedAccessException or IOException )
			{
				Log.Warning( $"GTA IV mount: cannot scan '{searchRoot}': {ex.Message}" );
				continue;
			}

			foreach ( var file in files )
			{
				var relative = NormalizeRelativePath( file );
				if ( Gta4MountPathPolicy.IsMapOrWorldPath( relative ) || !IsCharacterOrAnimationArchive( relative ) || !yielded.Add( relative ) )
					continue;

				yield return file;
			}
		}
	}

	private IEnumerable<string> EnumerateCandidateRpf2()
	{
		var yielded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var searchRoot in RpfSearchRoots )
		{
			if ( !GameFiles.DirectoryExists( searchRoot ) )
				continue;

			IEnumerable<string> files;
			try
			{
				files = GameFiles.FindFile( searchRoot, "*.rpf", recursive: true ).ToArray();
			}
			catch ( Exception ex ) when ( ex is UnauthorizedAccessException or IOException )
			{
				Log.Warning( $"GTA IV mount: cannot scan RPF2 root '{searchRoot}': {ex.Message}" );
				continue;
			}

			foreach ( var file in files )
			{
				var path = NormalizeRelativePath( file );
				if ( Gta4MountPathPolicy.IsMapOrWorldPath( path ) || !yielded.Add( path ) )
					continue;

				yield return file;
			}
		}
	}

	private static bool HasRpf2Magic( Stream stream )
	{
		if ( !stream.CanRead || !stream.CanSeek || stream.Length < sizeof( uint ) )
			return false;
		stream.Position = 0;
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, leaveOpen: true );
		return reader.ReadUInt32() == 0x32465052;
	}

	private static bool IsCharacterOrAnimationArchive( string relativePath )
	{
		var path = relativePath.ToLowerInvariant();
		if ( path.StartsWith( "pc/anim/", StringComparison.Ordinal ) || path.StartsWith( "update/pc/anim/", StringComparison.Ordinal ) )
			return true;

		if ( !path.StartsWith( "pc/models/cdimages/", StringComparison.Ordinal ) &&
			!path.StartsWith( "update/pc/models/cdimages/", StringComparison.Ordinal ) )
			return false;

		var archiveName = System.IO.Path.GetFileNameWithoutExtension( path );
		return archiveName.Contains( "ped", StringComparison.Ordinal ) || archiveName.Contains( "player", StringComparison.Ordinal );
	}

	private static string NormalizeRelativePath( string path ) => path.Replace( '\\', '/' ).TrimStart( '/' );
}

/// <summary>Loads one validated generic IMG3 entry directly from the user's archive.</summary>
internal sealed class Gta4Img3BinaryLoader : ResourceLoader<Gta4Mount>
{
	private readonly string archivePath;
	private readonly long offset;
	private readonly int size;

	public Gta4Img3BinaryLoader( string archivePath, long offset, int size )
	{
		this.archivePath = archivePath;
		this.offset = offset;
		this.size = size;
	}

	protected override object Load()
	{
		if ( !Gta4MountPathPolicy.IsSafeRelativePath( archivePath ) )
			throw new InvalidDataException( "The GTA IV archive path escaped the installation directory." );

		using var stream = Host.GameFiles.OpenRead( archivePath, System.IO.FileMode.Open );
		if ( offset < 0 || size < 0 || offset > stream.Length - size )
			throw new InvalidDataException( "The GTA IV IMG3 entry is outside the source archive." );

		stream.Position = offset;
		var bytes = new byte[size];
		stream.ReadExactly( bytes );
		return bytes;
	}
}

/// <summary>Loads one validated RPF2 entry from the user's archive on demand.</summary>
internal sealed class Gta4Rpf2BinaryLoader : ResourceLoader<Gta4Mount>
{
	private readonly string archivePath;
	private readonly Rpf2ArchiveIndex index;
	private readonly Rpf2Entry entry;

	public Gta4Rpf2BinaryLoader( string archivePath, Rpf2ArchiveIndex index, Rpf2Entry entry )
	{
		this.archivePath = archivePath;
		this.index = index;
		this.entry = entry;
	}

	protected override object Load()
	{
		if ( !Gta4MountPathPolicy.IsSafeRelativePath( archivePath ) || entry.IsDirectory )
			throw new InvalidDataException( "The GTA IV RPF2 entry path is invalid." );

		using var stream = Host.GameFiles.OpenRead( archivePath, System.IO.FileMode.Open );
		if ( index.Header.AreFilesEncrypted )
		{
			using var executable = Host.GameFiles.OpenRead( "GTAIV.exe", System.IO.FileMode.Open );
			return Rpf2ArchiveIndexReader.ReadPayload( stream, index, entry, executable );
		}

		return Rpf2ArchiveIndexReader.ReadPayload( stream, index, entry, executable: null );
	}
}
