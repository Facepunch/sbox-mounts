using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;

namespace ShadowsOfTheEmpire;

// Steam PE32, 1997-12-12. Read .data and two fixed star palette entries per group in .rdata.
// The table follows four copies of its count. Holes are not aliases.
internal sealed class PcPictures
{
	const int Start = 0xc8400;
	const int End = 0x365000;
	const int AddressBias = 0x401c00;
	const int Table = 0xcb038;
	const int Count = 1259;
	readonly Stream source;

	internal PcPictures( Stream source )
	{
		this.source = source;
		ValidateLayout( source );
		Span<byte> counts = stackalloc byte[16];
		Read( Table - 16, counts );
		for ( int i = 0; i < 16; i += 4 )
			if ( Word( counts, i ) != Count ) throw new InvalidDataException( "Unrecognized PC picture table" );
	}

	void Read( int offset, Span<byte> bytes )
	{
		if ( offset < Start || offset > End - bytes.Length ) throw new InvalidDataException( "Invalid PC picture range" );
		source.Position = offset;
		source.ReadExactly( bytes );
	}

	static int Word( ReadOnlySpan<byte> bytes, int offset ) => BinaryPrimitives.ReadInt32LittleEndian( bytes[offset..] );
	static int Pointer( ReadOnlySpan<byte> bytes, int offset ) => DataOffset( Word( bytes, offset ), 1 );

	internal static int DataOffset( int address, int size )
	{
		long offset = (long)address - AddressBias;
		if ( size < 0 || offset < Start || offset + size > End )
			throw new InvalidDataException( "Invalid Shadows.exe data pointer" );
		return (int)offset;
	}

	// The fixed addresses below depend on the Steam PE32 section layout.
	internal static void ValidateLayout( Stream file )
	{
		Span<byte> pe = stackalloc byte[496];
		file.Position = 0;
		file.ReadExactly( pe );
		if ( file.Length < End || !pe.StartsWith( "MZ"u8 ) || Word( pe, 60 ) != 128 ||
			Word( pe, 128 ) != 0x4550 || Word( pe, 132 ) != 0x7014c ||
			BinaryPrimitives.ReadUInt16LittleEndian( pe[148..] ) != 224 ||
			BinaryPrimitives.ReadUInt16LittleEndian( pe[152..] ) != 0x10b || Word( pe, 180 ) != 0x400000 ||
			!pe[416..].StartsWith( ".rdata\0\0"u8 ) || Word( pe, 428 ) != 0xb9000 ||
			Word( pe, 432 ) != 0x10e00 || Word( pe, 436 ) != 0xb7600 ||
			!pe[456..].StartsWith( ".data\0\0\0"u8 ) || Word( pe, 468 ) != 0xca000 ||
			Word( pe, 472 ) != End - Start || Word( pe, 476 ) != Start )
			throw new InvalidDataException( "Unsupported Shadows.exe layout. Expected the Windows Steam PE32 release." );
	}
	static byte Expand( int n ) => (byte)((n & 31) * 255 / 31);

	// 48FFF0, 490050. Three terminated XYZ lists in Shadows.exe .data.
	internal void ReadStars( int group, Action<Vector3, byte> add )
	{
		var (address, count) = group switch
		{
			2 => (0x73a508, 149),
			3 => (0x73ac10, 338),
			4 => (0x73bbf8, 855),
			_ => throw new InvalidDataException()
		};
		Span<byte> colors = stackalloc byte[2];
		// .rdata uses a different VA bias than the .data position lists.
		source.Position = 0x4c89ca + group * 4 - 0x401a00;
		source.ReadExactly( colors );
		byte gray = colors[1];
		source.Position = 0x4c8a12 + group * 4 - 0x401a00;
		source.ReadExactly( colors );
		if ( colors[1] != 255 ) throw new InvalidDataException();
		var data = new byte[(count + 1) * 12];
		Read( address - AddressBias, data );
		float F( int i ) => BitConverter.Int32BitsToSingle( Word( data, i ) );
		if ( F( count * 12 + 8 ) != -1 ) throw new InvalidDataException();
		for ( int i = 0; i < count * 12; i += 12 )
		{
			var p = new Vector3( F( i ), F( i + 4 ), F( i + 8 ) );
			if ( p.z == -1 || !float.IsFinite( p.LengthSquared ) ) throw new InvalidDataException();
			add( p, gray );
		}
	}

	// Type 9 references resolve through the PC float table, with frame 1
	// at the pointed value (unlike the level's angle channels).
	internal Vector3[] Heights( int reference, float constant, int frames )
	{
		if ( frames is < 1 or > 33 ) throw new InvalidDataException();
		var keys = new Vector3[frames];
		Span<byte> values = stackalloc byte[frames * 4];
		if ( reference != 0 )
		{
			ReadSeries( reference, values );
		}
		for ( int i = 0; i < frames; i++ )
		{
			float z = reference == 0 ? constant : BitConverter.Int32BitsToSingle( Word( values, i * 4 ) );
			if ( !float.IsFinite( z * PcMeshes.Scale ) ) throw new InvalidDataException();
			keys[i] = Vector3.Up * (z * PcMeshes.Scale);
		}
		return keys;
	}

	internal void ReadSeries( int reference, Span<byte> values )
	{
		int slot = reference & 0xffffff;
		if ( values.Length < 4 || values.Length % 4 != 0 || reference >> 24 != 9 || slot >= 1189 ) throw new InvalidDataException();
		Read( 0x73ec70 - AddressBias + slot * 4, values[..4] );
		int p = Pointer( values, 0 );
		if ( p < 0x7411a0 - AddressBias || p > 0x75f210 - AddressBias - values.Length )
			throw new InvalidDataException();
		Read( p, values );
	}

	internal Color32[] Decode( int id, out int width, out int height )
	{
		if ( (uint)id >= Count ) throw new InvalidDataException( "Invalid PC texture index" );
		Span<byte> header = stackalloc byte[44];
		Read( Table + 4 * id, header[..4] );
		int descriptor = Pointer( header, 0 );
		Read( descriptor, header );
		// PC stores the row count first, then pixels per row.
		height = BinaryPrimitives.ReadUInt16LittleEndian( header[28..] );
		width = BinaryPrimitives.ReadUInt16LittleEndian( header[30..] );
		if ( Word( header, 0 ) != 18 || width is < 1 or > 256 || height is < 1 or > 256 )
			throw new InvalidDataException( $"Invalid picture {id}" );

		int n = width * height;
		if ( Word( header, 4 ) == 2 && Word( header, 16 ) == 6 )
		{
			int rgba = Pointer( header, 32 );
			if ( Word( header, 36 ) != 0 || descriptor - rgba != 4 * n ) throw new InvalidDataException();
			var pixels = new byte[4 * n];
			Read( rgba, pixels );
			var result = new Color32[n];
			for ( int i = 0; i < n; i++ )
				result[i] = new Color32( pixels[4*i], pixels[4*i+1], pixels[4*i+2], pixels[4*i+3] );
			return result;
		}
		// DATA04 pistol grip 223. +32 points at a linear RGBA5551 plane.
		// A second, odd-row word-swapped copy follows a 24-byte separator.
		bool extended = Word( header, 4 ) == 3 && Word( header, 16 ) == 0x105;
		bool direct = extended || (Word( header, 4 ) == 1 && Word( header, 16 ) == 5);
		int palette = Word( header, 16 ) switch
		{
			5 or 0x105 when direct => 0,
			2 => 16,
			4 => 256,
			0 or 256 => 0,
			_ => throw new InvalidDataException( $"Unsupported picture format {id}" )
		};
		int start = Pointer( header, 32 );
		if ( extended && (width != height || width is not (16 or 32)) ) throw new InvalidDataException();
		int planeSpan = extended ? (width == 32 ? 5136 : 1552) : 2 * n;
		if ( direct && (Word( header, 36 ) != 0 || descriptor - start != planeSpan) )
			throw new InvalidDataException( $"Invalid direct picture {id}" );
		int bytes = direct ? n * 2 : palette == 256 ? n : (n + 1) / 2;
		var raw = new byte[bytes + palette * 2];
		Read( start, raw.AsSpan( 0, bytes ) );
		if ( palette != 0 )
		{
			int colorsAt = Pointer( header, 36 );
			// Picture 550 has an extra 16-byte row before its palette.
			int gap = colorsAt - start - bytes;
			if ( (gap != 0 && !(id == 550 && gap == 16)) || descriptor != colorsAt + palette * 2 )
				throw new InvalidDataException( $"Invalid palette {id}" );
			Read( colorsAt, raw.AsSpan( bytes ) );
		}
		var colors = new Color32[n];
		for ( int i = 0; i < n; i++ )
		{
			int index = direct ? i : palette == 256 ? raw[i] : raw[i / 2] >> (i % 2 == 0 ? 4 : 0) & 15;
			if ( !direct && palette == 0 )
			{
				byte gray = (byte)(index * 17);
				colors[i] = new Color32( gray, gray, gray, 255 );
				continue;
			}
			int c = BinaryPrimitives.ReadUInt16LittleEndian( raw.AsSpan( (direct ? 0 : bytes) + index * 2 ) );
			colors[i] = new Color32( Expand( c >> 11 ), Expand( c >> 6 ), Expand( c >> 1 ), (byte)((c & 1) * 255) );
		}
		return colors;
	}
}
