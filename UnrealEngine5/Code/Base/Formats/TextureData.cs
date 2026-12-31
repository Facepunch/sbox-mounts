namespace UnrealEngine5;

/// <summary>Cooked UE 5.1 Texture2D with inline and external mip data.</summary>
internal sealed class TextureData
{
	public readonly int Width, Height, Mips;
	public readonly ImageFormat Format;
	public readonly byte[] Pixels;

	public TextureData( PakFile pak, Package package )
	{
		var data = new PackageData( pak, package );
		var reader = data.Open( data.Root );
		SkipProperties( reader );
		if ( reader.Int32() != 0 ) reader.Take( 16 ); // UObject GUID
		reader.Take( 4 ); // UTexture and UTexture2D strip flags
		if ( reader.Int32() != 1 ) throw new InvalidDataException( "Expected cooked Texture2D." );
		reader.Take( 8 ); // Pixel format FName
		int platformStart = reader.Position;
		long platformEnd = platformStart + reader.Int64();
		if ( platformEnd != reader.End - 8 ) throw new InvalidDataException( "Invalid texture platform data size." );
		reader.Take( 16 ); // UE5 derived data reference
		reader.Take( 8 ); // Original dimensions, before the cook stripped any mips
		if ( reader.Int32() != 1 ) throw new NotSupportedException( "Expected a single texture slice." );

		Format = reader.String() switch
		{
			"PF_DXT1" => ImageFormat.DXT1,
			"PF_DXT5" => ImageFormat.DXT5,
			"PF_BC4" => ImageFormat.ATI1N,
			"PF_BC5" => ImageFormat.ATI2N,
			"PF_B8G8R8A8" => ImageFormat.BGRA8888,
			"PF_BC7" => ImageFormat.BC7,
			"PF_BC6H" => ImageFormat.BC6H,
			"PF_G8" => ImageFormat.I8,
			"PF_FloatRGBA" => ImageFormat.RGBA16161616F,
			"PF_R32_FLOAT" => ImageFormat.R32F,
			var format => throw new NotSupportedException( $"Texture format {format}." )
		};

		reader.Int32(); // First cooked mip
		int count = reader.Int32();
		if ( count is < 1 or > 16 ) throw new InvalidDataException( "Invalid mip count." );

		// Each mip has a 20-byte bulk header and three dimensions. The tail holds
		// the virtual texture flag, terminating FName.
		// External mips only live until we have assembled the reversed mip chain.
		using var storage = new PooledBuffer<byte>();
		if ( package.Bulk is int id ) pak.ReadBulk( id, storage );
		var bulk = storage.Span;
		int end = checked(reader.Remaining - 32 * count - 12 + bulk.Length);
		if ( end <= 0 ) throw new InvalidDataException( "Missing mip data." );
		Pixels = new byte[end];
		for ( int i = 0; i < count; i++ )
		{
			const int forceInline = 1 << 6, separateFile = 1 << 8;
			int flags = reader.Int32();
			int bytes = reader.Int32();
			int stored = reader.Int32();
			long offset = reader.Int64();
			if ( stored != bytes ) throw new NotSupportedException( "Compressed texture mip." );
			ReadOnlySpan<byte> pixels = (flags & (forceInline | separateFile)) switch
			{
				forceInline when offset == (long)data.HeaderSize + reader.Position => reader.Take( bytes ),
				separateFile => bulk.Slice( checked((int)offset), bytes ),
				_ => throw new InvalidDataException( "Invalid texture data location." )
			};
			int width = reader.Int32();
			int height = reader.Int32();
			if ( reader.Int32() != 1 || width <= 0 || height <= 0 ) throw new InvalidDataException( "Invalid mip dimensions." );

			// Cooked packages can retain empty records for stripped high-resolution mips.
			if ( Mips == 0 && bytes == 0 ) continue;
			if ( Mips == 0 ) (Width, Height) = (width, height);
			if ( width != Math.Max( 1, Width >> Mips ) || height != Math.Max( 1, Height >> Mips ) ||
				bytes != MipSize( width, height ) || bytes > end )
				throw new InvalidDataException( "Invalid texture mip." );

			// s&box stores the smallest mip first.
			Mips++;
			end -= bytes;
			pixels.CopyTo( Pixels.AsSpan( end ) );
		}

		if ( end != 0 || reader.Int32() != 0 ) throw new InvalidDataException( "Invalid texture mip chain." );
		reader.Take( 8 ); // Terminating FName (None is not necessarily name index 0)
		if ( reader.Remaining != 0 )
			throw new InvalidDataException( "Invalid texture export." );
	}

	int MipSize( int width, int height )
	{
		if ( Format == ImageFormat.I8 ) return checked(width * height);
		if ( Format == ImageFormat.RGBA16161616F ) return checked(width * height * 8);
		if ( Format is ImageFormat.BGRA8888 or ImageFormat.R32F ) return checked(width * height * 4);
		int blockSize = Format is ImageFormat.DXT1 or ImageFormat.ATI1N ? 8 : 16;
		return checked(((width + 3) / 4) * ((height + 3) / 4) * blockSize);
	}

	static void SkipProperties( UnrealReader reader )
	{
		foreach ( int i in reader.Properties() )
		{
			reader.Take( i switch
			{
				2 or 3 or 8 or 10 or 11 or 13 or 14 or 16 or 26 => 1,
				4 => 8, // ImportedSize
				5 => 16, // LightingGuid
				7 => 4, // LODBias
				20 => checked(reader.Int32() * 4), // Asset user data references
				_ => throw new NotSupportedException( $"Texture2D property {i}." )
			} );
		}
	}
}
