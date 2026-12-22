using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

public sealed class UeTextureData
{
	public int Width;
	public int Height;
	public string PixelFormat = string.Empty;
	public bool IsNormalMap;
	public bool Srgb = true;
	public UeColor[] Pixels = [];
}

/// <summary>One cooked mip. Small levels are kept inline; larger ones stay in the .ubulk file until requested.</summary>
public sealed class UeTextureMip
{
	public int Width;
	public int Height;
	public int Size;
	public byte[]? Inline;
	public long BulkOffset;
}

public sealed class UeTextureMipChain
{
	public string PixelFormat = string.Empty;
	public List<UeTextureMip> Mips = [];
}

public static class UeTexture
{
	public static UeTextureData Parse( Ue4Package package )
	{
		var export = package.FindExportByClass( "Texture2D" );
		if ( export == null ) throw new InvalidDataException( $"No Texture2D export in {package.PackagePath}" );
		return Parse( package, export );
	}

	public static UeTextureData Parse( Ue4Package package, UeExport export )
	{
		var props = package.GetProperties( export );
		var data = ReadHeader( package, export, out var cursor, out var format, out _ );

		var mipCooked = Ue4Package.ReadInt( data, ref cursor ) != 0;
		if ( !mipCooked ) throw new InvalidDataException( $"Mip 0 is not cooked in {package.PackagePath}" );
		var mipBytes = package.ReadBulkData( data, ref cursor, out var elementCount, out var bulkFlags, package.PackagePath );
		var mipX = Ue4Package.ReadInt( data, ref cursor );
		var mipY = Ue4Package.ReadInt( data, ref cursor );
		Ue4Package.ReadInt( data, ref cursor ); // SizeZ
		if ( mipX <= 0 || mipY <= 0 ) throw new InvalidDataException( $"Invalid mip 0 dimensions in {package.PackagePath}" );

		var compressionSettings = props.Find( "CompressionSettings" )?.StringValue ?? string.Empty;
		var lodGroup = props.Find( "LODGroup" )?.StringValue ?? string.Empty;
		var isNormalMap = compressionSettings.Equals( "TC_Normalmap", StringComparison.OrdinalIgnoreCase )
			|| lodGroup.Contains( "NormalMap", StringComparison.OrdinalIgnoreCase );
		var srgbProp = props.Find( "SRGB" );
		var srgb = srgbProp != null ? srgbProp.BoolValue : !isNormalMap;
		if ( isNormalMap ) srgb = false;

		var pixels = DecodeMip( mipBytes, mipX, mipY, format, package.PackagePath );
		return new UeTextureData
		{
			Width = mipX,
			Height = mipY,
			PixelFormat = format,
			IsNormalMap = isNormalMap,
			Srgb = srgb,
			Pixels = pixels
		};
	}

	static byte[] ReadHeader( Ue4Package package, UeExport export, out int cursor, out string format, out int mipCount )
	{
		var data = package.GetExportDataWithProperties( export, out cursor );
		var end = data.Length;
		Ue4Package.SkipObjectGuid( data, ref cursor, end );

		// UTexture strip flags
		if ( cursor + 2 > end ) throw new InvalidDataException( $"Truncated texture strip flags in {package.PackagePath}" );
		var textureGlobalStrip = data[cursor++];
		var textureClassStrip = data[cursor++];
		if ( ( textureGlobalStrip & 1 ) == 0 )
			throw new InvalidDataException( $"Texture source art is not stripped in {package.PackagePath}" );

		// UTexture2D strip flags and cooked flag
		if ( cursor + 2 > end ) throw new InvalidDataException( $"Truncated Texture2D strip flags in {package.PackagePath}" );
		cursor += 2;
		var cooked = Ue4Package.ReadInt( data, ref cursor ) != 0;
		if ( !cooked ) throw new InvalidDataException( $"Texture2D is not cooked in {package.PackagePath}" );

		var formatName = Ue4Package.ReadFName( data, ref cursor, package.Names );
		if ( string.IsNullOrEmpty( formatName ) || formatName.Equals( "None", StringComparison.OrdinalIgnoreCase ) )
			throw new InvalidDataException( $"Texture2D has no cooked pixel format in {package.PackagePath}" );
		cursor += 8; // per-format skip offset (absolute archive position)

		if ( cursor + 16 > end ) throw new InvalidDataException( $"Truncated platform data in {package.PackagePath}" );
		var sizeX = Ue4Package.ReadInt( data, ref cursor );
		var sizeY = Ue4Package.ReadInt( data, ref cursor );
		var packedData = Ue4Package.ReadUInt32( data, ref cursor );
		var platformFormat = Ue4Package.ReadFString( data, ref cursor );
		var firstMip = Ue4Package.ReadInt( data, ref cursor );
		mipCount = Ue4Package.ReadInt( data, ref cursor );
		if ( sizeX <= 0 || sizeY <= 0 || mipCount <= 0 || firstMip < 0 )
			throw new InvalidDataException( $"Invalid Texture2D dimensions/mips ({sizeX}x{sizeY}, first={firstMip}, count={mipCount}) in {package.PackagePath}" );
		if ( ( packedData & 0x80000000u ) != 0 )
			throw new InvalidDataException( $"Cubemap textures are unsupported ({package.PackagePath})" );
		format = string.IsNullOrEmpty( platformFormat ) ? formatName : platformFormat;
		return data;
	}

	/// <summary>
	/// Locate the cooked block-compressed mip chain without decoding or reading the large levels.
	/// Returns null when the texture is not block compressed.
	/// </summary>
	public static UeTextureMipChain? ReadMipChain( Ue4Package package )
	{
		const uint payloadInSeparateFile = 1u << 8;
		const uint optionalPayload = 1u << 11;
		const uint memoryMappedPayload = 1u << 12;
		const uint noOffsetFixUp = 1u << 16;

		var export = package.FindExportByClass( "Texture2D" );
		if ( export == null ) throw new InvalidDataException( $"No Texture2D export in {package.PackagePath}" );
		var data = ReadHeader( package, export, out var cursor, out var format, out var mipCount );
		var blockBytes = BlockBytes( format );
		if ( blockBytes == 0 ) return null;

		var chain = new UeTextureMipChain { PixelFormat = format };
		for ( var i = 0; i < mipCount; i++ )
		{
			Ue4Package.ReadInt( data, ref cursor ); // cooked
			var header = Ue4Package.ReadBulkDataHeader( data, ref cursor, package.PackagePath );
			var external = ( header.Flags & ( payloadInSeparateFile | memoryMappedPayload ) ) != 0;
			var inlineStart = cursor;
			if ( !external ) cursor += header.SizeOnDisk;
			var mip = new UeTextureMip
			{
				Width = Ue4Package.ReadInt( data, ref cursor ),
				Height = Ue4Package.ReadInt( data, ref cursor ),
				Size = header.SizeOnDisk
			};
			Ue4Package.ReadInt( data, ref cursor ); // SizeZ

			// Optional top levels live in a separate download; start from the first level that always ships.
			if ( chain.Mips.Count == 0 && ( header.Flags & optionalPayload ) != 0 ) continue;
			if ( mip.Width < 4 || mip.Height < 4 ) break;
			if ( mip.Size != ( mip.Width + 3 ) / 4 * ( ( mip.Height + 3 ) / 4 ) * blockBytes ) break;
			if ( chain.Mips.Count > 0 )
			{
				var previous = chain.Mips[^1];
				if ( mip.Width != previous.Width / 2 || mip.Height != previous.Height / 2 ) break;
			}
			if ( external ) mip.BulkOffset = header.Offset + ( ( header.Flags & noOffsetFixUp ) != 0 ? 0 : package.BulkDataStartOffset );
			else mip.Inline = data.AsSpan( inlineStart, mip.Size ).ToArray();
			chain.Mips.Add( mip );
		}
		return chain.Mips.Count > 0 ? chain : null;
	}

	static int BlockBytes( string format ) => format.ToUpperInvariant() switch
	{
		"PF_DXT1" or "PF_BC4" => 8,
		"PF_DXT3" or "PF_DXT5" or "PF_BC5" or "PF_BC7" => 16,
		_ => 0
	};

	internal static UeColor[] DecodeMip( byte[] data, int width, int height, string format, string packagePath )
	{
		var pixels = new UeColor[checked( width * height )];
		var blocksWide = ( width + 3 ) / 4;
		var blocksHigh = ( height + 3 ) / 4;
		var blockCount = checked( blocksWide * blocksHigh );

		switch ( format.ToUpperInvariant() )
		{
			case "PF_DXT1":
				DecodeBlocks( data, blockCount, 8, ( block, output ) => DecodeBc1( block, output, allowTransparent: true ), pixels, blocksWide, width, height, format, packagePath );
				break;
			case "PF_DXT3":
				DecodeBlocks( data, blockCount, 16, ( block, output ) => DecodeBc2( block, output ), pixels, blocksWide, width, height, format, packagePath );
				break;
			case "PF_DXT5":
				DecodeBlocks( data, blockCount, 16, ( block, output ) => DecodeBc3( block, output ), pixels, blocksWide, width, height, format, packagePath );
				break;
			case "PF_BC4":
				DecodeBlocks( data, blockCount, 8, ( block, output ) => DecodeBc4Single( block, output ), pixels, blocksWide, width, height, format, packagePath );
				break;
			case "PF_BC5":
				DecodeBlocks( data, blockCount, 16, ( block, output ) => DecodeBc5( block, output ), pixels, blocksWide, width, height, format, packagePath );
				break;
			case "PF_BC7":
				DecodeBlocks( data, blockCount, 16, ( block, output ) => Bc7.DecodeBlock( block, output ), pixels, blocksWide, width, height, format, packagePath );
				break;
			case "PF_B8G8R8A8":
				RequireBytes( data, width * height * 4, format, packagePath );
				for ( var i = 0; i < pixels.Length; i++ )
				{
					var o = i * 4;
					pixels[i] = new UeColor( data[o + 2], data[o + 1], data[o], data[o + 3] );
				}
				break;
			case "PF_R8G8B8A8":
				RequireBytes( data, width * height * 4, format, packagePath );
				for ( var i = 0; i < pixels.Length; i++ )
				{
					var o = i * 4;
					pixels[i] = new UeColor( data[o], data[o + 1], data[o + 2], data[o + 3] );
				}
				break;
			case "PF_G8":
				RequireBytes( data, width * height, format, packagePath );
				for ( var i = 0; i < pixels.Length; i++ )
				{
					var g = data[i];
					pixels[i] = new UeColor( g, g, g, 255 );
				}
				break;
			case "PF_A8":
				RequireBytes( data, width * height, format, packagePath );
				for ( var i = 0; i < pixels.Length; i++ )
				{
					var a = data[i];
					pixels[i] = new UeColor( a, a, a, a );
				}
				break;
			default:
				throw new InvalidDataException( $"Unsupported texture pixel format {format} in {packagePath}" );
		}
		return pixels;
	}

	delegate void BlockDecoder( ReadOnlySpan<byte> block, Span<UeColor> output );

	static void DecodeBlocks( byte[] data, int blockCount, int blockBytes, BlockDecoder decoder, UeColor[] pixels, int blocksWide, int width, int height, string format, string packagePath )
	{
		var required = checked( (long)blockCount * blockBytes );
		if ( data.Length < required )
			throw new InvalidDataException( $"Truncated {format} mip ({data.Length} < {required} bytes) in {packagePath}" );

		Span<UeColor> block = stackalloc UeColor[16];
		var blocksHigh = ( height + 3 ) / 4;
		for ( var by = 0; by < blocksHigh; by++ )
		{
			for ( var bx = 0; bx < blocksWide; bx++ )
			{
				var blockIndex = by * blocksWide + bx;
				decoder( data.AsSpan( blockIndex * blockBytes, blockBytes ), block );
				for ( var py = 0; py < 4; py++ )
				{
					var y = by * 4 + py;
					if ( y >= height ) continue;
					for ( var px = 0; px < 4; px++ )
					{
						var x = bx * 4 + px;
						if ( x >= width ) continue;
						pixels[y * width + x] = block[py * 4 + px];
					}
				}
			}
		}
	}

	static void RequireBytes( byte[] data, long required, string format, string packagePath )
	{
		if ( data.Length < required )
			throw new InvalidDataException( $"Truncated {format} mip ({data.Length} < {required} bytes) in {packagePath}" );
	}

	static UeColor[] DecodeBc1Colors( ReadOnlySpan<byte> block, bool allowTransparent )
	{
		var c0 = BinaryPrimitives.ReadUInt16LittleEndian( block );
		var c1 = BinaryPrimitives.ReadUInt16LittleEndian( block[2..] );
		var palette = new UeColor[4];
		var r0 = (byte)( ( ( c0 >> 11 ) & 0x1F ) * 255 / 31 );
		var g0 = (byte)( ( ( c0 >> 5 ) & 0x3F ) * 255 / 63 );
		var b0 = (byte)( ( c0 & 0x1F ) * 255 / 31 );
		var r1 = (byte)( ( ( c1 >> 11 ) & 0x1F ) * 255 / 31 );
		var g1 = (byte)( ( ( c1 >> 5 ) & 0x3F ) * 255 / 63 );
		var b1 = (byte)( ( c1 & 0x1F ) * 255 / 31 );
		palette[0] = new UeColor( r0, g0, b0, 255 );
		palette[1] = new UeColor( r1, g1, b1, 255 );
		if ( c0 > c1 || !allowTransparent )
		{
			palette[2] = new UeColor( (byte)( ( 2 * r0 + r1 ) / 3 ), (byte)( ( 2 * g0 + g1 ) / 3 ), (byte)( ( 2 * b0 + b1 ) / 3 ), 255 );
			palette[3] = new UeColor( (byte)( ( r0 + 2 * r1 ) / 3 ), (byte)( ( g0 + 2 * g1 ) / 3 ), (byte)( ( b0 + 2 * b1 ) / 3 ), 255 );
		}
		else
		{
			palette[2] = new UeColor( (byte)( ( r0 + r1 ) / 2 ), (byte)( ( g0 + g1 ) / 2 ), (byte)( ( b0 + b1 ) / 2 ), 255 );
			palette[3] = new UeColor( 0, 0, 0, 0 );
		}
		return palette;
	}

	static void DecodeBc1( ReadOnlySpan<byte> block, Span<UeColor> output, bool allowTransparent )
	{
		var palette = DecodeBc1Colors( block, allowTransparent );
		var bits = BinaryPrimitives.ReadUInt32LittleEndian( block[4..] );
		for ( var i = 0; i < 16; i++ )
			output[i] = palette[( bits >> ( i * 2 ) ) & 3];
	}

	static void DecodeBc2( ReadOnlySpan<byte> block, Span<UeColor> output )
	{
		var palette = DecodeBc1Colors( block[8..], allowTransparent: false );
		var bits = BinaryPrimitives.ReadUInt32LittleEndian( block[12..] );
		var alphaBits = BinaryPrimitives.ReadUInt64LittleEndian( block );
		for ( var i = 0; i < 16; i++ )
		{
			var c = palette[( bits >> ( i * 2 ) ) & 3];
			var a = (byte)( ( ( alphaBits >> ( i * 4 ) ) & 0xF ) * 17 );
			output[i] = new UeColor( c.R, c.G, c.B, a );
		}
	}

	static void DecodeBc3( ReadOnlySpan<byte> block, Span<UeColor> output )
	{
		var palette = DecodeBc1Colors( block[8..], allowTransparent: false );
		var bits = BinaryPrimitives.ReadUInt32LittleEndian( block[12..] );
		Span<byte> alpha = stackalloc byte[16];
		DecodeBc4Block( block[..8], alpha );
		for ( var i = 0; i < 16; i++ )
		{
			var c = palette[( bits >> ( i * 2 ) ) & 3];
			output[i] = new UeColor( c.R, c.G, c.B, alpha[i] );
		}
	}

	static void DecodeBc4Single( ReadOnlySpan<byte> block, Span<UeColor> output )
	{
		Span<byte> channel = stackalloc byte[16];
		DecodeBc4Block( block, channel );
		for ( var i = 0; i < 16; i++ )
		{
			var v = channel[i];
			output[i] = new UeColor( v, v, v, 255 );
		}
	}

	static void DecodeBc5( ReadOnlySpan<byte> block, Span<UeColor> output )
	{
		Span<byte> red = stackalloc byte[16];
		Span<byte> green = stackalloc byte[16];
		DecodeBc4Block( block, red );
		DecodeBc4Block( block[8..], green );
		for ( var i = 0; i < 16; i++ )
			output[i] = new UeColor( red[i], green[i], 255, 255 );
	}

	static void DecodeBc4Block( ReadOnlySpan<byte> block, Span<byte> output )
	{
		var a0 = block[0];
		var a1 = block[1];
		Span<byte> palette = stackalloc byte[8];
		palette[0] = a0;
		palette[1] = a1;
		if ( a0 > a1 )
		{
			for ( var i = 1; i < 7; i++ )
				palette[i + 1] = (byte)( ( ( 7 - i ) * a0 + i * a1 ) / 7 );
		}
		else
		{
			for ( var i = 1; i < 5; i++ )
				palette[i + 1] = (byte)( ( ( 5 - i ) * a0 + i * a1 ) / 5 );
			palette[6] = 0;
			palette[7] = 255;
		}
		ulong bits = 0;
		for ( var i = 0; i < 6; i++ )
			bits |= (ulong)block[2 + i] << ( i * 8 );
		for ( var i = 0; i < 16; i++ )
			output[i] = palette[(int)( ( bits >> ( i * 3 ) ) & 7 )];
	}
}
