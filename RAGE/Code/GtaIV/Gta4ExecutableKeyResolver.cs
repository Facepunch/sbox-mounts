using System;
using System.IO;
using System.Security.Cryptography;

namespace Gta4SBoxCompatibility.Mounting;

/// <summary>
/// Reads the archive key from the user's own GTAIV.exe. Only key locations and a
/// one-way fingerprint are in source; key bytes are never bundled or persisted.
/// </summary>
internal static class Gta4ExecutableKeyResolver
{
	private const int KeyLength = 32;
	private static readonly byte[] ExpectedKeyFingerprint = Convert.FromHexString( "DEA375EF1E6EF2223A1221C2C575C47BF17EFA5E" );

	// Published executable offsets for the supported retail PC builds. Trying the
	// locations against a fingerprint avoids trusting version-resource strings.
	private static readonly (string Build, long Offset)[] KnownLocations =
	{
		( "1.0.4.0", 0xB7AEF4 ),
		( "1.0.4r2", 0xBE1370 ),
		( "1.0.6.0", 0xBE6540 ),
		( "1.0.7.0", 0xBE7540 ),
		( "1.0.8.0", 0xC95FD8 ),
		( "1.2.0.32", 0xC5B33C ),
		( "1.2.0.43", 0xC5B33C ),
		( "1.2.0.59", 0xC5B73C )
	};

	public static Gta4KeyMaterial ReadFrom( Stream executable )
	{
		if ( executable is null || !executable.CanRead || !executable.CanSeek )
			throw new Gta4ArchiveFormatException( "GTAIV.exe must be readable and seekable to resolve the archive key" );

		foreach ( var location in KnownLocations )
		{
			if ( location.Offset < 0 || location.Offset + KeyLength > executable.Length )
				continue;

			executable.Position = location.Offset;
			var candidate = new byte[KeyLength];
			executable.ReadExactly( candidate );

			var fingerprint = SHA1.HashData( candidate );
			var matches = CryptographicOperations.FixedTimeEquals( fingerprint, ExpectedKeyFingerprint );
			CryptographicOperations.ZeroMemory( fingerprint );

			if ( matches )
				return new Gta4KeyMaterial( location.Build, candidate );

			CryptographicOperations.ZeroMemory( candidate );
		}

		throw new Gta4ArchiveFormatException( "GTAIV.exe does not match a supported GTA IV archive-key location" );
	}
}

/// <summary>Short-lived key bytes copied from the user's executable and cleared on dispose.</summary>
internal sealed class Gta4KeyMaterial : IDisposable
{
	private byte[] bytes;

	public string Build { get; }
	public byte[] Bytes => bytes;

	public Gta4KeyMaterial( string build, byte[] bytes )
	{
		Build = build;
		this.bytes = bytes ?? throw new ArgumentNullException( nameof( bytes ) );
	}

	public void Dispose()
	{
		if ( bytes is null )
			return;

		CryptographicOperations.ZeroMemory( bytes );
		bytes = null;
	}
}
