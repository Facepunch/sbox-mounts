using System.Buffers.Binary;

namespace Unity;

internal enum TextureFormat
{
	Alpha8 = 1,
	RGB24 = 3,
	RGBA32 = 4,
	ARGB32 = 5,
	RGB565 = 7,
	DXT1 = 10,
	DXT5 = 12,
	BGRA32 = 14,
	RGBAHalf = 17,
	RGB9e5Float = 22,
	BC6H = 24,
	BC7 = 25,
	BC4 = 26,
	BC5 = 27,
	DXT1Crunched = 28,
	DXT5Crunched = 29,
	R8 = 63
}

/// <summary>A 2D texture or cubemap's pixels, largest mip first. Cubemaps hold all the mips of a face before the next.</summary>
internal sealed class TextureData
{
	public string Name { get; }
	public int Width { get; }
	public int Height { get; }
	public int Mips { get; }
	public int Faces { get; }
	public ImageFormat Format { get; }
	public byte[] Pixels { get; }
	/// <summary>Whether the pixels are gamma encoded, as colours are, rather than linear data.</summary>
	public bool IsSrgb { get; }

	public TextureData( UnityData game, ObjectRef asset )
	{
		var reader = asset.Open();
		(Name, Width, Height, var format, Mips, Faces, IsSrgb) = Header( reader, asset );
		reader.SkipBytes();
		var pixels = reader.Bytes().ToArray();
		long offset = reader.Int64();
		int size = reader.Int32();
		var source = reader.String();
		if ( size > 0 ) pixels = game.Read( source, offset, size );
		if ( Width <= 0 || Height <= 0 || pixels.Length == 0 )
			throw new InvalidDataException( $"Texture {Name} has no pixels." );

		(Format, Pixels) = format switch
		{
			TextureFormat.Alpha8 => (ImageFormat.RGBA8888, Expand( pixels, 1, p => (255, 255, 255, p[0]) )),
			TextureFormat.R8 => (ImageFormat.RGBA8888, Expand( pixels, 1, p => (p[0], 0, 0, 255) )),
			TextureFormat.RGB24 => (ImageFormat.RGBA8888, Expand( pixels, 3, p => (p[0], p[1], p[2], 255) )),
			TextureFormat.ARGB32 => (ImageFormat.RGBA8888, Expand( pixels, 4, p => (p[1], p[2], p[3], p[0]) )),
			TextureFormat.RGB565 => (ImageFormat.RGBA8888, Expand( pixels, 2, p => Unpack565( p[0] | p[1] << 8 ) )),
			TextureFormat.RGBA32 => (ImageFormat.RGBA8888, pixels),
			TextureFormat.BGRA32 => (ImageFormat.BGRA8888, pixels),
			TextureFormat.RGBAHalf => (ImageFormat.RGBA16161616F, pixels),
			TextureFormat.RGB9e5Float => (ImageFormat.RGBA16161616F, ExpandShared( pixels )),
			TextureFormat.DXT1 => (ImageFormat.DXT1, pixels),
			TextureFormat.DXT5 => (ImageFormat.DXT5, pixels),
			TextureFormat.DXT1Crunched => (ImageFormat.DXT1, Crunch.Decode( pixels )),
			TextureFormat.DXT5Crunched => (ImageFormat.DXT5, Crunch.Decode( pixels )),
			TextureFormat.BC4 => (ImageFormat.ATI1N, pixels),
			TextureFormat.BC5 => (ImageFormat.ATI2N, pixels),
			TextureFormat.BC6H => (ImageFormat.BC6H, pixels),
			TextureFormat.BC7 => (ImageFormat.BC7, pixels),
			_ => throw new NotSupportedException( $"Texture {Name} has unsupported format {format}." )
		};
	}

	/// <summary>Whether a texture is gamma encoded, from its header, or null for formats without (floats, one or two channels).</summary>
	public static bool? IsGammaEncoded( ObjectRef asset ) =>
		Header( asset.Open(), asset ) is var header && header.Format is TextureFormat.RGBAHalf or TextureFormat.RGB9e5Float or TextureFormat.BC6H or TextureFormat.BC4 or TextureFormat.BC5
			? null : header.Srgb;

	static (string Name, int Width, int Height, TextureFormat Format, int Mips, int Faces, bool Srgb) Header( ObjectReader reader, ObjectRef asset )
	{
		var name = reader.String();
		reader.Skip( asset.File.Fields.TextureFlags( asset.Class ) );
		int width = reader.Int32(), height = reader.Int32();
		reader.Skip( 8 ); // image size, stripped mips
		var format = (TextureFormat)reader.Int32();
		int mips = reader.Int32();
		reader.Skip( 4 ); // flags
		if ( asset.File.Fields.HasMipGroup( asset.Class ) )
		{
			reader.SkipBytes(); // mipmap limit group
			reader.Skip( 4 ); // streaming flag
		}
		reader.Skip( 4 ); // streaming priority
		int faces = reader.Int32();
		reader.Skip( 4 + 24 + 4 ); // dimension, sampler settings, lightmap format
		return (name, width, height, format, mips, faces, reader.Int32() == 1);
	}
	static (int, int, int, int) Unpack565( int color )
	{
		int r = color >> 11 & 31, g = color >> 5 & 63, b = color & 31;
		return (r << 3 | r >> 2, g << 2 | g >> 4, b << 3 | b >> 2, 255);
	}

	delegate (int R, int G, int B, int A) Unpack( ReadOnlySpan<byte> pixel );

	static byte[] Expand( byte[] source, int stride, Unpack unpack )
	{
		var pixels = new byte[source.Length / stride * 4];
		for ( int i = 0; i < pixels.Length / 4; i++ )
		{
			var (r, g, b, a) = unpack( source.AsSpan( i * stride, stride ) );
			pixels[i * 4] = (byte)r;
			pixels[i * 4 + 1] = (byte)g;
			pixels[i * 4 + 2] = (byte)b;
			pixels[i * 4 + 3] = (byte)a;
		}
		return pixels;
	}

	/// <summary>Half floats from 9-bit mantissas sharing a 5-bit exponent, as HDRP stores IES profiles.</summary>
	static byte[] ExpandShared( byte[] source )
	{
		var pixels = new byte[source.Length * 2];
		for ( int i = 0; i < source.Length / 4; i++ )
		{
			uint packed = BinaryPrimitives.ReadUInt32LittleEndian( source.AsSpan( i * 4 ) );
			float scale = MathF.Pow( 2, (int)(packed >> 27) - 24 );
			for ( int channel = 0; channel < 3; channel++ )
				BinaryPrimitives.WriteHalfLittleEndian( pixels.AsSpan( i * 8 + channel * 2 ), (Half)((packed >> (channel * 9) & 511) * scale) );
			BinaryPrimitives.WriteHalfLittleEndian( pixels.AsSpan( i * 8 + 6 ), (Half)1 );
		}
		return pixels;
	}

	/// <summary>The size in bytes of one mip of one face.</summary>
	public int MipSize( int mip )
	{
		int width = Math.Max( Width >> mip, 1 ), height = Math.Max( Height >> mip, 1 );
		int blocks = (width + 3) / 4 * ((height + 3) / 4);
		return Format switch
		{
			ImageFormat.DXT1 or ImageFormat.ATI1N => blocks * 8,
			ImageFormat.DXT5 or ImageFormat.ATI2N or ImageFormat.BC6H or ImageFormat.BC7 => blocks * 16,
			ImageFormat.RGBA16161616F => width * height * 8,
			_ => width * height * 4
		};
	}
}
