using System;
using System.IO;

namespace TheSims4.Textures;

/// <summary>Sims 4 RLE2 / RLES (specular) block-compressed image decoder.
/// Format and opcode semantics ported from the Sims4Mount fork by TheDimin (@TheDimin,
/// https://github.com/TheDimin/sbox-public/tree/Sims4Mount/engine/Mounting/Sandbox.Mounting.Sims4).
/// Header: "DXT5", u32 version ("RLE2" 0x32454C52 or "RLES" 0x53454C52), u16 width,
/// u16 height, u16 mipCount, u16 zero; then per-mip offset tables, then command streams
/// expanding to DXT5 blocks (8-byte alpha + 8-byte colour per 4x4 block).</summary>
public static class RleImageDecoder
{
	const uint FourCcDxt5 = 0x35545844u;
	const uint VersionRle2 = 0x32454C52u;
	const uint VersionRles = 0x53454C52u;
	static readonly byte[] FullOpaqueAlpha = { 0x00, 0x05, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };

	struct MipHeader
	{
		public int CommandOffset, Offset0, Offset1, Offset2, Offset3, Offset4;
	}

	public static DecodedImage Decode( byte[] data )
	{
		if ( data.Length < 16 ) throw new InvalidDataException( "RLE image too short" );
		using var r = new BinaryReader( new MemoryStream( data ) );
		uint fourcc = r.ReadUInt32();
		if ( fourcc != FourCcDxt5 ) throw new NotSupportedException( $"RLE fourcc 0x{fourcc:X8}" );
		uint version = r.ReadUInt32();
		if ( version != VersionRle2 && version != VersionRles ) throw new NotSupportedException( $"RLE version 0x{version:X8}" );
		bool specular = version == VersionRles;
		int width = r.ReadUInt16();
		int height = r.ReadUInt16();
		int mipCount = r.ReadUInt16();
		ushort unknown = r.ReadUInt16();
		if ( width <= 0 || height <= 0 || width > 16384 || height > 16384 )
			throw new InvalidDataException( $"Bad RLE dimensions {width}x{height}" );
		if ( unknown != 0 ) throw new InvalidDataException( $"RLE header unknown field 0x{unknown:X4} != 0" );
		if ( mipCount <= 0 ) throw new InvalidDataException( "RLE image has no mips" );
		if ( mipCount > 20 ) throw new InvalidDataException( $"RLE mip count {mipCount} implausible" );

		var mips = new MipHeader[mipCount + 1];
		for ( int i = 0; i < mipCount; i++ )
		{
			var m = new MipHeader
			{
				CommandOffset = r.ReadInt32(),
				Offset2 = r.ReadInt32(),
				Offset3 = r.ReadInt32(),
				Offset0 = r.ReadInt32(),
				Offset1 = r.ReadInt32(),
			};
			if ( specular ) m.Offset4 = r.ReadInt32();
			mips[i] = m;
		}
		// Sentinel entry mirrors the fork's parser (end of last mip's streams).
		var sentinel = new MipHeader
		{
			CommandOffset = mips[0].Offset2,
			Offset2 = mips[0].Offset3,
			Offset3 = mips[0].Offset0,
			Offset0 = mips[0].Offset1,
		};
		if ( specular )
		{
			sentinel.Offset1 = mips[0].Offset4;
			sentinel.Offset4 = data.Length;
		}
		else
		{
			sentinel.Offset1 = data.Length;
		}
		mips[mipCount] = sentinel;

		// Decode mip 0 only: our texture loader uploads a single base mip built by Texture.WithMips().
		int blocksX = ( width + 3 ) / 4, blocksY = ( height + 3 ) / 4;
		int blockCount = blocksX * blocksY;
		var blocks = new byte[(long)blockCount * 16];
		int written = 0;
		var mip = mips[0];
		var next = mips[1];
		int o0 = mip.Offset0, o1 = mip.Offset1, o2 = mip.Offset2, o3 = mip.Offset3, o4 = mip.Offset4;
		int commandEnd = Math.Min( next.CommandOffset, data.Length );
		for ( int commandOffset = mip.CommandOffset; commandOffset + 2 <= commandEnd && written < blockCount; commandOffset += 2 )
		{
			ushort command = BitConverter.ToUInt16( data, commandOffset );
			int op = command & 3;
			int count = command >> 2;
			if ( op == 0 )
			{
				int n = Math.Min( count, blockCount - written );
				written += n; // already zero-initialized: fully transparent blocks
			}
			else if ( op == 1 )
			{
				for ( int j = 0; j < count && written < blockCount; j++ )
				{
					CopyBlockPart( data, o0, 2, blocks, written * 16 );
					CopyBlockPart( data, o1, 6, blocks, written * 16 + 2 );
					CopyBlockPart( data, o2, 4, blocks, written * 16 + 8 );
					CopyBlockPart( data, o3, 4, blocks, written * 16 + 12 );
					written++;
					o0 += 2; o1 += 6; o2 += 4; o3 += 4;
					if ( specular ) o4 += 16;
				}
			}
			else if ( op == 2 )
			{
				for ( int j = 0; j < count && written < blockCount; j++ )
				{
					if ( specular )
					{
						CopyBlockPart( data, o0, 2, blocks, written * 16 );
						CopyBlockPart( data, o1, 6, blocks, written * 16 + 2 );
						CopyBlockPart( data, o2, 4, blocks, written * 16 + 8 );
						CopyBlockPart( data, o3, 4, blocks, written * 16 + 12 );
						o0 += 2; o1 += 6; o2 += 4; o3 += 4;
					}
					else
					{
						Array.Copy( FullOpaqueAlpha, 0, blocks, written * 16, 8 );
						CopyBlockPart( data, o2, 4, blocks, written * 16 + 8 );
						CopyBlockPart( data, o3, 4, blocks, written * 16 + 12 );
						o2 += 4; o3 += 4;
					}
					written++;
				}
			}
			else
			{
				throw new NotSupportedException( $"RLE opcode {op}" );
			}
			_ = o4;
		}
		if ( written < blockCount ) throw new InvalidDataException( $"RLE stream produced {written} of {blockCount} blocks" );
		return ImageDecoders.DecodeBc3Blocks( blocks, width, height );
	}

	static void CopyBlockPart( byte[] src, int srcOffset, int count, byte[] dst, int dstOffset )
	{
		if ( srcOffset < 0 || srcOffset + count > src.Length )
			throw new InvalidDataException( "RLE block stream offset out of range" );
		Array.Copy( src, srcOffset, dst, dstOffset, count );
	}
}
