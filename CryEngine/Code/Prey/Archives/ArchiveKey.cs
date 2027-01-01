using System;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;

namespace Prey.Archives;

/// <summary>
/// The public key that the game opens its own archives with, taken from the user's copy of the game. Every archive comes
/// with the keys to its files, wrapped so that this one unwraps them.
/// </summary>
internal sealed class ArchiveKey
{
	public const int MessageSize = 128;

	readonly BigInteger modulus, exponent;

	ArchiveKey( BigInteger modulus, BigInteger exponent ) => (this.modulus, this.exponent) = (modulus, exponent);

	/// <summary>Finds the key in the game's code, or returns null when it isn't there.</summary>
	public static ArchiveKey Find( Stream code )
	{
		// An RSA public key as DER: a sequence of a 1024-bit number, with a leading zero, and 65537
		ReadOnlySpan<byte> start = new byte[] { 0x30, 0x81, 0x89, 0x02, 0x81, 0x81, 0x00 };
		ReadOnlySpan<byte> end = new byte[] { 0x02, 0x03, 0x01, 0x00, 0x01 };
		const int size = 7 + MessageSize + 5;

		var buffer = new byte[1 << 20];
		int kept = 0;
		while ( true )
		{
			int read = code.Read( buffer, kept, buffer.Length - kept );
			if ( read <= 0 )
				return null;

			int length = kept + read;
			var data = buffer.AsSpan( 0, length );
			for ( int from = 0; ; )
			{
				int found = data.Slice( from ).IndexOf( start );
				if ( found < 0 || from + found + size > length )
					break;
				var key = data.Slice( from + found, size );
				if ( key.EndsWith( end ) )
					return new ArchiveKey( new BigInteger( key.Slice( 7, MessageSize ), isUnsigned: true, isBigEndian: true ), 65537 );
				from += found + 1;
			}

			// One could lie across the edge
			kept = Math.Min( size - 1, length );
			data.Slice( length - kept ).ToArray().CopyTo( buffer, 0 );
		}
	}

	/// <summary>Unwraps a message (RSA with OAEP padding and SHA-256), or returns null when it was made for another key.</summary>
	public byte[] Unwrap( ReadOnlySpan<byte> message )
	{
		var value = BigInteger.ModPow( new BigInteger( message, isUnsigned: true, isBigEndian: true ), exponent, modulus );
		var bytes = value.ToByteArray( isUnsigned: true, isBigEndian: true );
		if ( bytes.Length > MessageSize )
			return null;
		var plain = new byte[MessageSize];
		bytes.CopyTo( plain, MessageSize - bytes.Length );

		const int hash = 32;
		var seed = plain.AsSpan( 1, hash );
		var data = plain.AsSpan( 1 + hash );
		// The seed is hidden by the data, and the data by the seed
		Mask( seed, data );
		Mask( data, seed );
		if ( plain[0] != 0 || !data.Slice( 0, hash ).SequenceEqual( SHA256.HashData( ReadOnlySpan<byte>.Empty ) ) )
			return null;

		int at = hash;
		while ( at < data.Length && data[at] == 0 )
			at++;
		return at < data.Length && data[at] == 1 ? data.Slice( at + 1 ).ToArray() : null;
	}

	/// <summary>Takes the mask that <paramref name="seed"/> makes off <paramref name="target"/>.</summary>
	static void Mask( Span<byte> target, ReadOnlySpan<byte> seed )
	{
		var input = new byte[seed.Length + 4];
		seed.CopyTo( input );
		for ( int at = 0, count = 0; at < target.Length; at += 32, count++ )
		{
			input[^1] = (byte)count;
			var hash = SHA256.HashData( input );
			for ( int i = 0; i < 32 && at + i < target.Length; i++ )
				target[at + i] ^= hash[i];
		}
	}
}
