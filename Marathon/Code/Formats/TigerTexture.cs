using Marathon.Tiger;

namespace Marathon.Formats;

/// <summary>
/// Texture header (entry type 32, subtype 1, 64 bytes):
///   0x00 u32 total data size (all mips), 0x04 u32 DXGI format,
///   0x20 u16 0xCAFE, 0x22 u16 width, 0x24 u16 height, 0x26 u16 depth, 0x28 u16 array size,
///   0x2D u8 mip count, 0x3C u32 "large buffer" tag (top mips) or 0xFFFFFFFF.
/// The header entry's Reference is the small data entry holding the remaining (smaller) mips;
/// the full chain is large buffer + small data.
/// </summary>
public readonly record struct TigerTexture( int DataSize, uint Format, int Width, int Height, int Depth, int ArraySize, int Mips, uint LargeBuffer )
{
	public static TigerTexture Read( byte[] h ) => new(
		(int)BitConverter.ToUInt32( h, 0 ),
		BitConverter.ToUInt32( h, 4 ),
		BitConverter.ToUInt16( h, 0x22 ),
		BitConverter.ToUInt16( h, 0x24 ),
		BitConverter.ToUInt16( h, 0x26 ),
		BitConverter.ToUInt16( h, 0x28 ),
		h[0x2D],
		BitConverter.ToUInt32( h, 0x3C ) );

	public bool IsSrgb => Format is 29 or 72 or 75 or 78 or 91 or 99;

	/// <summary>Bytes per 4x4 block for block-compressed formats, or 0 if not block compressed.</summary>
	static int BlockBytes( uint format ) => format switch
	{
		>= 70 and <= 72 => 8,   // BC1
		>= 73 and <= 78 => 16,  // BC2, BC3
		>= 79 and <= 81 => 8,   // BC4
		>= 82 and <= 84 => 16,  // BC5
		>= 94 and <= 99 => 16,  // BC6H, BC7
		_ => 0
	};

	static int PixelBytes( uint format ) => format switch
	{
		>= 27 and <= 32 => 4,   // R8G8B8A8
		>= 87 and <= 93 => 4,   // B8G8R8A8 / X8
		10 => 8,                // R16G16B16A16_FLOAT
		2 => 16,                // R32G32B32A32_FLOAT
		61 or 62 or 63 or 64 or 65 => 1, // R8
		49 or 50 or 51 => 2,    // R8G8
		35 => 4,                // R16G16
		_ => 0
	};

	public bool IsSupported => BlockBytes( Format ) > 0 || PixelBytes( Format ) > 0;

	public int MipSize( int mip )
	{
		int w = Math.Max( 1, Width >> mip ), h = Math.Max( 1, Height >> mip );
		int block = BlockBytes( Format );
		if ( block > 0 ) return Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 ) * block;
		return w * h * PixelBytes( Format );
	}

	/// <summary>True for the one- and two-channel formats s&amp;box's DDS loader rejects.</summary>
	public bool NeedsExpansion => Format is >= 60 and <= 65 or >= 48 and <= 52 or 35;

	/// <summary>Expands one mip of an R8 / R8G8 texture to RGBA8888 (R into RGB, G into alpha).</summary>
	public byte[] ToRgba( byte[] mipData, int mip )
	{
		int pixels = Math.Max( 1, Width >> mip ) * Math.Max( 1, Height >> mip );
		if ( Format == 35 )
		{
			// The high byte of each channel is plenty.
			var high = new byte[pixels * 4];
			for ( int i = 0; i < pixels; i++ )
			{
				high[i * 4] = high[i * 4 + 1] = high[i * 4 + 2] = mipData[i * 4 + 1];
				high[i * 4 + 3] = mipData[i * 4 + 3];
			}
			return high;
		}
		int channels = Format is >= 48 and <= 52 ? 2 : 1;
		if ( mipData.Length < pixels * channels ) throw new InvalidDataException( "texture data too small" );
		var rgba = new byte[pixels * 4];
		for ( int i = 0; i < pixels; i++ )
		{
			byte r = mipData[i * channels];
			rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = r;
			rgba[i * 4 + 3] = channels == 2 ? mipData[i * 2 + 1] : (byte)255;
		}
		return rgba;
	}

	/// <summary>Mips a chain of this many bytes covers, and the bytes they take.</summary>
	public (int Mips, int Size) Covered( long available )
	{
		int mips = 0, size = 0;
		for ( int m = 0; m < Math.Max( 1, Mips ); m++ )
		{
			int s = MipSize( m );
			if ( size + s > available ) break;
			size += s;
			mips++;
		}
		if ( mips == 0 ) throw new InvalidDataException( $"texture data too small ({available} bytes for {Width}x{Height} format {Format})" );
		return (mips, size);
	}

	/// <summary>
	/// A DX10 DDS header (148 bytes) for <paramref name="mips"/> levels starting at mip <paramref name="first"/>.
	/// </summary>
	public byte[] DdsHeader( int first, int mips )
	{
		using var ms = new MemoryStream( 148 );
		using var w = new BinaryWriter( ms );
		w.Write( 0x20534444u ); // "DDS "
		w.Write( 124 );
		w.Write( 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000 );
		w.Write( Math.Max( 1, Height >> first ) );
		w.Write( Math.Max( 1, Width >> first ) );
		w.Write( MipSize( first ) );
		w.Write( 0 );       // depth
		w.Write( mips );
		for ( int i = 0; i < 11; i++ ) w.Write( 0 );
		// pixel format: FourCC "DX10"
		w.Write( 32 );
		w.Write( 0x4 );
		w.Write( 0x30315844u );
		for ( int i = 0; i < 5; i++ ) w.Write( 0 );
		w.Write( 0x1000 | 0x400000 | 0x8 ); // caps: texture, mipmap, complex
		for ( int i = 0; i < 4; i++ ) w.Write( 0 );
		// DX10 header
		w.Write( Format == 29 ? 28 : Format ); // the loader has no sRGB RGBA8
		w.Write( 3 );       // TEXTURE2D
		w.Write( 0 );
		w.Write( 1 );
		w.Write( 0 );
		return ms.ToArray();
	}
}

/// <summary>
/// A texture as a DDS file, read from the packages as it is asked for. The engine seeks past the
/// mip levels it doesn't need, so their blocks are never read or decompressed.
/// </summary>
public sealed class TigerTextureStream( byte[] header, (TigerPackage Package, int Entry)[] parts, long skip, long size ) : Stream
{
	long _position;

	public override bool CanRead => true;
	public override bool CanSeek => true;
	public override bool CanWrite => false;
	public override long Length => header.Length + size;
	public override long Position { get => _position; set => _position = value; }

	public override long Seek( long offset, SeekOrigin origin ) => _position = origin switch
	{
		SeekOrigin.Begin => offset,
		SeekOrigin.Current => _position + offset,
		_ => Length + offset
	};

	public override int Read( byte[] buffer, int offset, int count ) => Read( buffer.AsSpan( offset, count ) );

	public override int Read( Span<byte> buffer )
	{
		int total = 0;
		while ( total < buffer.Length && _position < Length )
		{
			int n = ReadSome( buffer[total..] );
			if ( n == 0 ) break;
			total += n;
			_position += n;
		}
		return total;
	}

	int ReadSome( Span<byte> buffer )
	{
		if ( _position < header.Length )
		{
			int h = Math.Min( buffer.Length, header.Length - (int)_position );
			header.AsSpan( (int)_position, h ).CopyTo( buffer );
			return h;
		}
		long at = _position - header.Length + skip;
		long left = Length - _position;
		foreach ( var (package, entry) in parts )
		{
			int length = package.Entries[entry].FileSize;
			if ( at >= length ) { at -= length; continue; }
			int n = (int)Math.Min( Math.Min( buffer.Length, length - at ), left );
			package.ReadEntry( entry, (int)at, buffer[..n] );
			return n;
		}
		return 0;
	}

	public override void Flush() { }
	public override void SetLength( long value ) => throw new NotSupportedException();
	public override void Write( byte[] buffer, int offset, int count ) => throw new NotSupportedException();
}
