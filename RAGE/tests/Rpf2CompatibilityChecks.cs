using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Gta4SBoxCompatibility.Mounting;

var checks = new List<(string Name, Action Run)>
{
	( "Synthetic RPF2 table reads directory count from flags word", CheckSyntheticIndex ),
	( "Repeated AES-256-ECB transform round-trips a synthetic block stream", CheckRepeatedAesTransform ),
	( "Compressed binary entry expands to declared length", CheckCompressedBinary ),
	( "Resource offset strips the packed resource type byte", CheckResourcePayload ),
	( "Unsafe RPF2 path component is rejected", CheckUnsafeName ),
	( "Out-of-range RPF2 directory is rejected", CheckBadDirectoryRange ),
	( "Cyclic RPF2 directory graph is rejected", CheckCyclicDirectoryGraph ),
	( "Map, world, and nested archive resources stay excluded", CheckMapExclusions )
};

foreach ( var check in checks )
{
	check.Run();
	Console.WriteLine( $"PASS {check.Name}" );
}

var installRoot = Environment.GetEnvironmentVariable( "GTAIV_TEST_ROOT" );
if ( !string.IsNullOrWhiteSpace( installRoot ) )
{
	CheckInstalledRpf2Archives( installRoot );
	Console.WriteLine( "PASS Installed GTA IV RPF2 archives, entries, and payloads" );
}
else
{
	Console.WriteLine( "SKIP installed-game checks (set GTAIV_TEST_ROOT to a local GTA IV installation)" );
}

Console.WriteLine( $"{checks.Count} synthetic RPF2 checks passed." );

static void CheckSyntheticIndex()
{
	var (archiveBytes, expectedCompressed, expectedResource) = MakeSyntheticArchive();
	using var archive = new MemoryStream( archiveBytes, writable: false );
	using var executable = new MemoryStream();
	var index = Rpf2ArchiveIndexReader.Read( archive, executable );
	Equal( 4, index.Entries.Count );
	Equal( 3u, index.Entries[0].ChildCount );
	Equal( "models/packed.txt", index.Entries[2].Path );
	Equal( "models/actor.wft", index.Entries[3].Path );
	True( index.Entries[3].IsResource );
	SequenceEqual( expectedCompressed, ReadPayload( archive, index, index.Entries[2] ) );
	SequenceEqual( expectedResource, ReadPayload( archive, index, index.Entries[3] ) );
}

static void CheckRepeatedAesTransform()
{
	var key = Enumerable.Range( 0, 32 ).Select( value => (byte)( value * 7 + 3 ) ).ToArray();
	var original = Enumerable.Range( 0, 64 ).Select( value => (byte)( value * 13 + 11 ) ).ToArray();
	var encrypted = (byte[])original.Clone();

	using var aes = Aes.Create();
	aes.KeySize = 256;
	aes.Mode = CipherMode.ECB;
	aes.Padding = PaddingMode.None;
	aes.Key = key;
	for ( var round = 0; round < 16; round++ )
	{
		using var encryptor = aes.CreateEncryptor();
		var next = encryptor.TransformFinalBlock( encrypted, 0, encrypted.Length );
		CryptographicOperations.ZeroMemory( encrypted );
		encrypted = next;
	}

	var encryptedSnapshot = (byte[])encrypted.Clone();
	var decrypted = Rpf2ArchiveIndexReader.DecryptRepeatedAesEcb( encrypted, key );
	SequenceEqual( original, decrypted );
	SequenceEqual( encryptedSnapshot, encrypted );
	CryptographicOperations.ZeroMemory( key );
	CryptographicOperations.ZeroMemory( encrypted );
	CryptographicOperations.ZeroMemory( encryptedSnapshot );
	CryptographicOperations.ZeroMemory( decrypted );
}

static void CheckCompressedBinary()
{
	var (archiveBytes, expected, _) = MakeSyntheticArchive();
	using var archive = new MemoryStream( archiveBytes, writable: false );
	using var executable = new MemoryStream();
	var index = Rpf2ArchiveIndexReader.Read( archive, executable );
	SequenceEqual( expected, ReadPayload( archive, index, index.Entries.Single( entry => entry.IsCompressed ) ) );
}

static void CheckResourcePayload()
{
	var (archiveBytes, _, expected) = MakeSyntheticArchive();
	using var archive = new MemoryStream( archiveBytes, writable: false );
	using var executable = new MemoryStream();
	var index = Rpf2ArchiveIndexReader.Read( archive, executable );
	var resource = index.Entries.Single( entry => entry.IsResource );
	Equal( 5, (int)resource.ResourceType );
	SequenceEqual( expected, ReadPayload( archive, index, resource ) );
}

static void CheckUnsafeName()
{
	var bytes = MakeSyntheticArchive( overrideResourceName: "../outside.wft" ).Archive;
	using var archive = new MemoryStream( bytes, writable: false );
	using var executable = new MemoryStream();
	Throws<Gta4ArchiveFormatException>( () => Rpf2ArchiveIndexReader.Read( archive, executable ) );
}

static void CheckBadDirectoryRange()
{
	var bytes = MakeSyntheticArchive( invalidRootRange: true ).Archive;
	using var archive = new MemoryStream( bytes, writable: false );
	using var executable = new MemoryStream();
	Throws<Gta4ArchiveFormatException>( () => Rpf2ArchiveIndexReader.Read( archive, executable ) );
}

static void CheckCyclicDirectoryGraph()
{
	var names = Encoding.Latin1.GetBytes( "root\0models\0nested\0leaf.bin\0" );
	const int count = 4;
	const int tocStart = 0x800;
	var tocBytes = count * 16 + names.Length;
	var bytes = new byte[0x1000];
	WriteUInt32( bytes, 0, 0x32465052 );
	WriteUInt32( bytes, 4, (uint)tocBytes );
	WriteUInt32( bytes, 8, count );
	WriteUInt32( bytes, 12, 0 );
	WriteUInt32( bytes, 16, 0 );
	WriteUInt32( bytes, 20, 0 );
	var table = new byte[tocBytes];
	WriteEntry( table, 0, 0, 0, 0x80000001, 3 );
	WriteEntry( table, 1, 5, 0, 0x80000002, 1 );
	WriteEntry( table, 2, 12, 0, 0x80000001, 1 );
	WriteEntry( table, 3, 19, 0, 0, 0 );
	Array.Copy( names, 0, table, count * 16, names.Length );
	Array.Copy( table, 0, bytes, tocStart, table.Length );
	using var archive = new MemoryStream( bytes, writable: false );
	using var executable = new MemoryStream();
	Throws<Gta4ArchiveFormatException>( () => Rpf2ArchiveIndexReader.Read( archive, executable ) );
}

static void CheckMapExclusions()
{
	True( Gta4MountPathPolicy.IsMapOrWorldPath( "pc/models/cdimages/world.rpf" ) );
	True( Gta4MountPathPolicy.IsMapOrWorldPath( "raw/pc/data/game.rpf/maps/area/file.bin" ) );
	True( Gta4MountPathPolicy.IsMapResourceName( "scene/placement.ipl" ) );
	True( Gta4MountPathPolicy.IsMapResourceName( "nested/stream.img" ) );
	True( Gta4MountPathPolicy.IsMapResourceName( "nested/archive.rpf" ) );
	True( Gta4MountPathPolicy.IsSafeRelativePath( "pc/data/foo..bar.rpf" ) );
	False( Gta4MountPathPolicy.IsSafeRelativePath( "../outside.rpf" ) );
	False( Gta4MountPathPolicy.IsSafeRelativePath( "pc/../outside.rpf" ) );
	False( Gta4MountPathPolicy.IsMapOrWorldPath( "pc/models/cdimages/playerped.rpf/models/player.wft" ) );
	False( Gta4MountPathPolicy.IsMapResourceName( "models/player.wft" ) );
}

static (byte[] Archive, byte[] CompressedLogical, byte[] Resource) MakeSyntheticArchive( string overrideResourceName = null, bool invalidRootRange = false )
{
	var compressedLogical = Encoding.UTF8.GetBytes( "RPF2 compressed binary fixture" );
	byte[] compressed;
	using ( var compressedStream = new MemoryStream() )
	{
		using ( var deflate = new DeflateStream( compressedStream, CompressionLevel.SmallestSize, leaveOpen: true ) )
			deflate.Write( compressedLogical );
		compressed = compressedStream.ToArray();
	}

	var resource = new byte[] { 0x52, 0x53, 0x43, 0x05, 0x01, 0x02, 0x03, 0x04 };
	var names = Encoding.Latin1.GetBytes( "root\0models\0packed.txt\0" + ( overrideResourceName ?? "actor.wft" ) + "\0" );
	const int count = 4;
	const int tocStart = 0x800;
	const int compressedOffset = 0x1000;
	const int resourceOffset = 0x1100;
	var tocBytes = count * 16 + names.Length;
	var archiveSize = resourceOffset + resource.Length;
	var bytes = new byte[archiveSize];
	WriteUInt32( bytes, 0, 0x32465052 );
	WriteUInt32( bytes, 4, (uint)tocBytes );
	WriteUInt32( bytes, 8, count );
	WriteUInt32( bytes, 12, 0 );
	WriteUInt32( bytes, 16, 0 );
	WriteUInt32( bytes, 20, 0 );

	var table = new byte[tocBytes];
	WriteEntry( table, 0, 0, 0, 0x80000001, invalidRootRange ? 0x3fffffffu : 3u );
	WriteEntry( table, 1, 5, 0, 0x80000002, 2 );
	WriteEntry( table, 2, 12, (uint)compressedLogical.Length, compressedOffset, 0x40000000u | (uint)compressed.Length );
	WriteEntry( table, 3, 23, (uint)resource.Length, (uint)resourceOffset | 5u, 0x80000000u );
	Array.Copy( names, 0, table, count * 16, names.Length );
	Array.Copy( table, 0, bytes, tocStart, table.Length );
	Array.Copy( compressed, 0, bytes, compressedOffset, compressed.Length );
	Array.Copy( resource, 0, bytes, resourceOffset, resource.Length );
	return (bytes, compressedLogical, resource);
}

static void CheckInstalledRpf2Archives( string root )
{
	var executablePath = Path.Combine( root, "GTAIV.exe" );
	if ( !File.Exists( executablePath ) )
		throw new FileNotFoundException( "GTAIV_TEST_ROOT does not contain GTAIV.exe." );

	var roots = new[] { "pc/data", "pc/models/cdimages", "update/pc/data", "update/pc/models/cdimages" };
	var archivePaths = roots
		.Select( relative => Path.Combine( root, relative.Replace( '/', Path.DirectorySeparatorChar ) ) )
		.Where( Directory.Exists )
		.SelectMany( directory => Directory.EnumerateFiles( directory, "*.rpf", SearchOption.AllDirectories ) )
		.Distinct( StringComparer.OrdinalIgnoreCase )
		.ToArray();
	var indexed = 0;
	var readResources = 0;
	var readEncryptedBodies = 0;
	var checkedPlayerModel = false;
	var checkedEncryptedText = false;

	foreach ( var path in archivePaths )
	{
		using var archive = File.OpenRead( path );
		if ( archive.Length < 4 )
			continue;
		using ( var reader = new BinaryReader( archive, Encoding.UTF8, leaveOpen: true ) )
			if ( reader.ReadUInt32() != 0x32465052 )
				continue;

		using var executable = File.OpenRead( executablePath );
		var index = Rpf2ArchiveIndexReader.Read( archive, executable );
		indexed++;
		foreach ( var entry in index.Files )
		{
			if ( entry.StoredSize == 0 )
				continue;
			using var entryExecutable = index.Header.AreFilesEncrypted ? File.OpenRead( executablePath ) : null;
			var bytes = Rpf2ArchiveIndexReader.ReadPayload( archive, index, entry, entryExecutable );
			Equal( entry.LogicalSize, bytes.LongLength );
			if ( entry.IsResource )
				readResources++;
			if ( index.Header.AreFilesEncrypted )
				readEncryptedBodies++;

			if ( Path.GetFileName( path ).Equals( "playerped.rpf", StringComparison.OrdinalIgnoreCase ) && entry.Name.Equals( "player.wft", StringComparison.OrdinalIgnoreCase ) )
			{
				True( entry.IsResource );
				Equal( 112, (int)entry.ResourceType );
				Equal( 28878L, bytes.LongLength );
				True( bytes.Length >= 4 && bytes[0] == 0x52 && bytes[1] == 0x53 && bytes[2] == 0x43 && bytes[3] == 0x05 );
				checkedPlayerModel = true;
			}

			if ( Path.GetFileName( path ).Equals( "game.rpf", StringComparison.OrdinalIgnoreCase ) )
			{
				True( index.Header.AreFilesEncrypted );
				Equal( "data/taskparams.txt", entry.Path );
				var decodedText = new UTF8Encoding( false, true ).GetString( bytes );
				True( decodedText.Length > 0 && decodedText.Any( char.IsLetterOrDigit ) );
				True( decodedText.Contains( '\n' ) || decodedText.Contains( '\r' ) );
				checkedEncryptedText = true;
			}
		}
	}

	True( indexed >= 1 );
	True( readResources >= 1 );
	True( readEncryptedBodies >= 1 );
	True( checkedPlayerModel );
	True( checkedEncryptedText );
	Console.WriteLine( $"Installed check: {indexed} RPF2 archives; {readResources} RSC resources; {readEncryptedBodies} encrypted file bodies." );
}

static byte[] ReadPayload( Stream archive, Rpf2ArchiveIndex index, Rpf2Entry entry ) =>
	Rpf2ArchiveIndexReader.ReadPayload( archive, index, entry, executable: null );

static void WriteEntry( byte[] toc, int index, uint nameOffset, uint size, uint offset, uint flags )
{
	var start = index * 16;
	WriteUInt32( toc, start, nameOffset );
	WriteUInt32( toc, start + 4, size );
	WriteUInt32( toc, start + 8, offset );
	WriteUInt32( toc, start + 12, flags );
}

static void WriteUInt32( byte[] bytes, int offset, uint value ) =>
	BitConverter.GetBytes( value ).CopyTo( bytes, offset );

static void Equal<T>( T expected, T actual ) where T : notnull
{
	if ( !EqualityComparer<T>.Default.Equals( expected, actual ) )
		throw new InvalidOperationException( $"Expected {expected}, got {actual}." );
}

static void True( bool value ) => Equal( true, value );
static void False( bool value ) => Equal( false, value );

static void SequenceEqual( byte[] expected, byte[] actual )
{
	if ( !expected.AsSpan().SequenceEqual( actual ) )
		throw new InvalidOperationException( "Byte sequence did not match the expected fixture." );
}

static void Throws<T>( Action action ) where T : Exception
{
	try
	{
		action();
	}
	catch ( T )
	{
		return;
	}
	throw new InvalidOperationException( $"Expected {typeof( T ).Name}." );
}
