using System.IO.Compression;

namespace Unity;

/// <summary>The Vorbis setup headers FMOD leaves out of its samples, found by the CRC32 it keeps in their place.</summary>
internal static partial class VorbisSetups
{
	/// <summary>Block sizes, and whether each mode uses the large block.</summary>
	public sealed record Setup( int SmallBlock, int LargeBlock, bool[] LargeModes, byte[] Packet );

	static readonly Lazy<Dictionary<uint, Setup>> setups = new( Read );

	public static Setup Find( uint crc ) => setups.Value.GetValueOrDefault( crc );

	// Each: CRC32, block size exponents (small | large << 4), mode count, a byte per mode for its block, packet length, packet.
	static Dictionary<uint, Setup> Read()
	{
		using var stream = new DeflateStream( new MemoryStream( Convert.FromBase64String( Packed ) ), CompressionMode.Decompress );
		using var reader = new BinaryReader( stream );
		var result = new Dictionary<uint, Setup>();
		for ( int i = 0; i < Count; i++ )
		{
			uint crc = reader.ReadUInt32();
			int sizes = reader.ReadByte();
			var modes = reader.ReadBytes( reader.ReadByte() ).Select( m => m != 0 ).ToArray();
			result[crc] = new( 1 << (sizes & 15), 1 << (sizes >> 4), modes, reader.ReadBytes( reader.ReadInt32() ) );
		}
		return result;
	}
}
