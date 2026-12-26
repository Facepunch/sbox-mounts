using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Source1.Vtmb;

/// <summary>
/// Bloodlines splits every texture into a <c>.tth</c> header and a zlib-compressed <c>.ttz</c>
/// payload. The header embeds a standard VTF 7.x header, thumbnail and smallest mips; the payload
/// inflates to the remaining, larger mips. Concatenated, the two are an ordinary VTF image.
/// </summary>
internal static class TthFile
{
	private const int MaxImageSize = 256 * 1024 * 1024;

	public static byte[] ToVtf( ReadOnlySpan<byte> tth, Stream ttz, string sourceName )
	{
		// "TTH\0", u16 version, u8 mip count, u8 inline mips, u32 VTF blob length, then
		// (mip count + 1) rows of {u32 image length, u32 compressed length}; the last row holds totals.
		if ( tth.Length < 20 || !tth.StartsWith( "TTH\0"u8 ) )
			throw new InvalidDataException( $"{sourceName}: not a TTH texture header." );
		var mipCount = tth[6];
		var blobLength = BinaryPrimitives.ReadUInt32LittleEndian( tth[8..] );
		var totals = 12 + mipCount * 8;
		if ( totals + 8 > tth.Length )
			throw new InvalidDataException( $"{sourceName}: truncated TTH mip table." );
		var imageLength = BinaryPrimitives.ReadUInt32LittleEndian( tth[totals..] );

		var vtf = tth.IndexOf( "VTF\0"u8 );
		if ( vtf < 0 )
			throw new InvalidDataException( $"{sourceName}: TTH has no embedded VTF header." );
		// Some compilers leave allocation fill after the meaningful bytes; the blob length bounds them.
		var blob = tth[vtf..];
		if ( blobLength > 0 && blobLength <= blob.Length )
			blob = blob[..(int)blobLength];

		// A header that already holds the whole image needs no payload, even if one exists.
		if ( ttz is null || imageLength <= blob.Length )
			return blob.ToArray();
		if ( imageLength > MaxImageSize )
			throw new InvalidDataException( $"{sourceName}: TTH declares an oversized image." );

		var result = new byte[(int)imageLength];
		blob.CopyTo( result );
		var written = blob.Length + Inflate( ttz, result.AsSpan( blob.Length ) );
		if ( written != result.Length )
			throw new InvalidDataException( $"{sourceName}: TTZ payload holds {written - blob.Length} of {result.Length - blob.Length} expected bytes." );
		return result;
	}

	/// <summary>A stream positioned at the embedded VTF header, for reading texture metadata cheaply.</summary>
	public static Stream OpenVtfHeader( Stream tth, string sourceName )
	{
		if ( tth.Length > 64 * 1024 * 1024 )
			throw new InvalidDataException( $"{sourceName}: texture header is too large." );
		var bytes = new byte[tth.Length];
		tth.ReadExactly( bytes );
		if ( !bytes.AsSpan().StartsWith( "TTH\0"u8 ) )
			throw new InvalidDataException( $"{sourceName}: not a TTH texture header." );
		var vtf = bytes.AsSpan().IndexOf( "VTF\0"u8 );
		if ( vtf < 0 )
			throw new InvalidDataException( $"{sourceName}: TTH has no embedded VTF header." );
		return new MemoryStream( bytes, vtf, bytes.Length - vtf, writable: false );
	}

	private static int Inflate( Stream ttz, Span<byte> destination )
	{
		// Some payloads carry a bad Adler-32 trailer, so inflate the raw deflate stream after the zlib header.
		Span<byte> header = stackalloc byte[2];
		ttz.ReadExactly( header );
		if ( (header[0] & 0x0F) != 8 || ((header[0] << 8) | header[1]) % 31 != 0 )
			throw new InvalidDataException( "TTZ payload is not a zlib stream." );
		using var inflater = new DeflateStream( ttz, CompressionMode.Decompress, leaveOpen: true );
		var total = 0;
		while ( total < destination.Length )
		{
			var read = inflater.Read( destination[total..] );
			if ( read == 0 )
				break;
			total += read;
		}
		return total;
	}
}
