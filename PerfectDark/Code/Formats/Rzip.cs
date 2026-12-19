namespace PerfectDark.Formats;

/// <summary>
/// The ROM's compressed block: bytes 11 73, a 3-byte big-endian inflated length, then raw deflate.
/// Format reference: src/lib/rzip_c.c in fgsfdsfgs/perfect_dark.
/// </summary>
public static class Rzip
{
	public const int HeaderSize = 5;

	public static bool Is1173( byte[] d, int o ) => o >= 0 && o + HeaderSize <= d.Length && d[o] == 0x11 && d[o + 1] == 0x73;

	public static int InflatedLength( byte[] d, int o ) => d[o + 2] << 16 | d[o + 3] << 8 | d[o + 4];

	/// <param name="consumed">Bytes the whole block occupied, header included.</param>
	public static byte[] Inflate( byte[] d, int o, out int consumed )
	{
		if ( !Is1173( d, o ) ) throw new System.IO.InvalidDataException( "Not a compressed block" );
		var plain = Formats.Inflate.Raw( d, o + HeaderSize, InflatedLength( d, o ), out int used );
		consumed = used + HeaderSize;
		return plain;
	}
}
