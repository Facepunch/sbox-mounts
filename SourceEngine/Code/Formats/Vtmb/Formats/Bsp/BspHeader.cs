using System;
using System.IO;

namespace Source1.Vtmb;

/// <summary>
/// The VBSP version 17 header: <c>int ident, int version, lump_t[64], int mapRevision</c>.
/// Bloodlines' <c>lump_t</c> is <c>{int fileofs, filelen, version; char fourCC[4]}</c>; lumps are never compressed.
/// </summary>
internal sealed class BspHeader
{
	internal const int Size = 8 + 64 * 16 + 4;
	internal const int Version = 17;
	internal long Start { get; }
	internal (int offset, int length, int version)[] Lumps { get; } = new (int, int, int)[64];

	internal BspHeader( Stream stream )
	{
		if ( !stream.CanRead || !stream.CanSeek )
			throw new ArgumentException( "BSP loading requires a readable, seekable stream.", nameof( stream ) );
		Start = stream.Position;
		var remaining = stream.Length - Start;
		if ( remaining < Size )
			throw new InvalidDataException( "Invalid BSP file size." );
		Span<byte> header = stackalloc byte[Size];
		stream.ReadExactly( header );
		if ( BitConverter.ToInt32( header[..4] ) != 0x50534256 )
			throw new InvalidDataException( "Expected a little-endian VBSP file." );
		var version = BitConverter.ToInt32( header.Slice( 4, 4 ) );
		if ( version != Version )
			throw new NotSupportedException( $"BSP version {version} is not a Bloodlines map (expected {Version})." );
		for ( var i = 0; i < Lumps.Length; i++ )
		{
			var data = header.Slice( 8 + i * 16, 12 );
			var lump = (offset: BitConverter.ToInt32( data[..4] ), length: BitConverter.ToInt32( data.Slice( 4, 4 ) ),
				version: BitConverter.ToInt32( data.Slice( 8, 4 ) ));
			BspFile.ValidateRange( lump.offset, lump.length, remaining, $"BSP lump {i}" );
			if ( lump.length > 0 && lump.offset < Size )
				throw new InvalidDataException( $"BSP lump {i} overlaps the header." );
			Lumps[i] = lump;
		}
	}
}
