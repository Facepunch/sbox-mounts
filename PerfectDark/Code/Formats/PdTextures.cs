using System;
using System.IO;

namespace PerfectDark.Formats;

/// <summary>The pixel formats a texture can be stored in. The numbers are the ones in the ROM.</summary>
public enum PdTexFormat
{
	Rgba32 = 0,
	Rgba16 = 1,
	Rgb24 = 2,
	Rgb15 = 3,
	Ia16 = 4,
	Ia8 = 5,
	Ia4 = 6,
	I8 = 7,
	I4 = 8,
	Ci8Rgba16 = 9,
	Ci4Rgba16 = 10,
	Ci8Ia16 = 11,
	Ci4Ia16 = 12,
}

/// <summary>A decoded texture: the largest level of detail, as tightly packed RGBA.</summary>
public sealed class PdImage
{
	public int Width;
	public int Height;
	public PdTexFormat Format;

	/// <summary>Width * Height * 4 bytes. Intensity-only formats come out grey with their intensity as alpha.</summary>
	public byte[] Rgba;

	/// <summary>True if any pixel is less than fully opaque.</summary>
	public bool HasAlpha;

	public int SurfaceType;
	public int SoundSurfaceType;

	public bool IsIntensityOnly => Format is PdTexFormat.I8 or PdTexFormat.I4;
}

/// <summary>
/// The ROM's numbered textures. Each list entry is eight bytes: the low 24 bits of the first word are
/// the offset of the texture's data, the top two nibbles describe the surface.
/// Reference: struct texture in src/include/types.h and texLoad in src/game/texdecompress.c.
/// </summary>
public sealed class PdTextures
{
	readonly PdRom _rom;

	public PdTextures( PdRom rom )
	{
		_rom = rom;
		Count = (PdRomLayout.TextureListEnd - PdRomLayout.TextureListOffset) / 8 - 1;
	}

	/// <summary>How many texture numbers there are. Some have no data.</summary>
	public int Count { get; }

	uint Entry( int n ) => Be.U32( _rom.Bytes, PdRomLayout.TextureListOffset + n * 8 );

	void Span( int n, out int offset, out int length )
	{
		if ( n < 0 || n >= Count ) throw new ArgumentOutOfRangeException( nameof( n ), $"No texture {n}" );
		int start = (int)(Entry( n ) & 0xFFFFFF);
		int end = (int)(Entry( n + 1 ) & 0xFFFFFF);
		offset = PdRomLayout.TextureDataOffset + start;
		length = end - start;
		if ( length < 0 || offset + length > PdRomLayout.TextureListOffset ) length = 0;
	}

	public bool HasData( int n )
	{
		Span( n, out _, out int length );
		return length > 0;
	}

	public int SurfaceType( int n ) => (int)(Entry( n ) >> 24 & 0xF);
	public int SoundSurfaceType( int n ) => (int)(Entry( n ) >> 28 & 0xF);

	/// <summary>Decode a texture. Null if it has no data or no size.</summary>
	public PdImage Decode( int n )
	{
		Span( n, out int offset, out int length );
		if ( length <= 0 ) return null;

		PdImage image;
		try
		{
			image = PdTextureCodec.DecodeBlob( _rom.Bytes, offset, length );
		}
		catch ( InvalidDataException e )
		{
			throw new InvalidDataException( $"Texture {n:x4}: {e.Message}" );
		}

		if ( image is null ) return null;
		image.SurfaceType = SurfaceType( n );
		image.SoundSurfaceType = SoundSurfaceType( n );
		return image;
	}
}
