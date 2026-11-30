using System.Buffers.Binary;
using System.Numerics;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Loads the DDS formats that have been needed so far: DXT1, DXT3 and DXT5, and uncompressed pixels with up to 32 bits.
/// </summary>
public sealed class TextureLoader( ArchiveEntry entry ) : WeakLoader<Texture>
{
	const int HeaderSize = 128;
	const int Faces = 6;

	const uint PixelFormatFourCC = 0x4;
	const uint CapsCubemap = 0x200;

	const uint FourCCDxt1 = 0x31545844;
	const uint FourCCDxt3 = 0x33545844;
	const uint FourCCDxt5 = 0x35545844;

	sealed record Contents( int Width, int Height, int Mips, bool IsCubemap, ImageFormat Format, byte[] Pixels );

	volatile WeakReference<Contents> prepared;

	/// <summary>
	/// Read it ahead of time, which can be done on any thread.
	/// </summary>
	/// <param name="kept">What has to be kept for that to be of any use.</param>
	internal void Prepare( ICollection<object> kept )
	{
		if ( Loaded is { } texture )
		{
			kept.Add( texture );
			return;
		}

		if ( prepared is not { } weak || !weak.TryGetTarget( out var contents ) )
			prepared = new WeakReference<Contents>( contents = ReadContents() );
		kept.Add( contents );
	}

	protected override Texture Create()
	{
		var contents = prepared is { } weak && weak.TryGetTarget( out var read ) ? read : ReadContents();
		prepared = null;

		if ( contents.IsCubemap )
			return Texture.CreateCube( contents.Width, contents.Height, contents.Format ).WithName( Path ).WithStaticUsage().WithData( contents.Pixels ).Finish();

		return Texture.Create( contents.Width, contents.Height, contents.Format ).WithName( Path ).WithMips( contents.Mips ).WithStaticUsage().WithData( contents.Pixels ).Finish();
	}

	Contents ReadContents()
	{
		var data = entry.Read();
		if ( data.Length < HeaderSize || !data.AsSpan( 0, 4 ).SequenceEqual( "DDS "u8 ) )
			throw new InvalidDataException( $"Not a DDS texture: {entry.Path}" );

		int height = checked((int)Field( data, 12 ));
		int width = checked((int)Field( data, 16 ));
		int mips = (int)Math.Clamp( Field( data, 28 ), 1, BitOperations.Log2( (uint)Math.Max( Math.Max( width, height ), 1 ) ) + 1 );
		bool cubemap = (Field( data, 112 ) & CapsCubemap) != 0;

		ImageFormat format;
		byte[] pixels;
		if ( (Field( data, 80 ) & PixelFormatFourCC) != 0 )
		{
			uint code = Field( data, 84 );
			format = code switch
			{
				FourCCDxt1 => ImageFormat.DXT1,
				FourCCDxt3 => ImageFormat.DXT3,
				FourCCDxt5 => ImageFormat.DXT5,
				_ => throw new InvalidDataException( $"Unsupported DDS format {code:x8}: {entry.Path}" )
			};
			int blockSize = format == ImageFormat.DXT1 ? 8 : 16;
			pixels = TakePixels( data, width, height, cubemap, ref mips, ( w, h ) => Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * blockSize );
		}
		else
		{
			format = ImageFormat.RGBA8888;
			int bytes = (int)Field( data, 88 ) / 8;
			if ( bytes is < 1 or > 4 )
				throw new InvalidDataException( $"Unsupported DDS pixel size {bytes}: {entry.Path}" );
			pixels = TakePixels( data, width, height, cubemap, ref mips, ( w, h ) => w * h * bytes );
			pixels = Unpack( pixels, bytes, Field( data, 92 ), Field( data, 96 ), Field( data, 100 ), Field( data, 104 ) );
		}

		return new Contents( width, height, mips, cubemap, format, pixels );
	}

	static uint Field( byte[] data, int offset ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( offset ) );

	/// <summary>
	/// The texture's pixels, without any mips that are missing from the end of the file. DDS stores the largest mip
	/// first, but textures are created from the smallest. Only the largest mip of each of a cubemap's faces is taken.
	/// </summary>
	byte[] TakePixels( byte[] data, int width, int height, bool cubemap, ref int mips, Func<int, int, int> measure )
	{
		var levels = new List<Range>();
		int offset = HeaderSize, total = 0;
		bool Take( int level, bool keep )
		{
			int length = measure( Math.Max( 1, width >> level ), Math.Max( 1, height >> level ) );
			if ( length > data.Length - offset )
				return false;
			if ( keep )
			{
				levels.Add( offset..(offset + length) );
				total += length;
			}
			offset += length;
			return true;
		}

		if ( cubemap )
		{
			for ( int i = 0; i < Faces * mips; i++ )
				Take( i % mips, i % mips == 0 );
			if ( levels.Count < Faces )
				throw new InvalidDataException( $"DDS cubemap is truncated: {entry.Path}" );
			mips = 1;
		}
		else
		{
			while ( levels.Count < mips && Take( levels.Count, true ) ) { }
			if ( levels.Count == 0 )
				throw new InvalidDataException( $"DDS texture is truncated: {entry.Path}" );
			mips = levels.Count;
			levels.Reverse();
		}

		var pixels = new byte[total];
		int written = 0;
		foreach ( var level in levels )
		{
			var source = data.AsSpan( level );
			source.CopyTo( pixels.AsSpan( written ) );
			written += source.Length;
		}
		return pixels;
	}

	static byte[] Unpack( byte[] source, int bytes, uint red, uint green, uint blue, uint alpha )
	{
		// A lone channel is grayscale.
		if ( green == 0 && blue == 0 )
			green = blue = red;

		var pixels = new byte[source.Length / bytes * 4];
		for ( int i = 0, o = 0; i + bytes <= source.Length; i += bytes, o += 4 )
		{
			uint value = 0;
			for ( int b = 0; b < bytes; b++ )
				value |= (uint)source[i + b] << b * 8;

			pixels[o] = Channel( value, red, 0 );
			pixels[o + 1] = Channel( value, green, 0 );
			pixels[o + 2] = Channel( value, blue, 0 );
			pixels[o + 3] = Channel( value, alpha, 255 );
		}
		return pixels;
	}

	static byte Channel( uint value, uint mask, byte missing )
	{
		if ( mask == 0 )
			return missing;
		int shift = BitOperations.TrailingZeroCount( mask );
		return (byte)((ulong)((value & mask) >> shift) * 255 / (mask >> shift));
	}
}
