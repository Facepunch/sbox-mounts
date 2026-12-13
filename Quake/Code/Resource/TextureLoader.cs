using System;
using System.Buffers.Binary;

namespace Quake;

internal sealed class TextureLoader( string game, string file ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( Host.PaletteColors( game ) is not { } palette ) return null;
		var (width, height, transparent, data) = Host.ReadFile( game, file, ReadPicture );
		if ( data is null ) return null;

		var imageData = new Color32[data.Length];
		for ( int i = 0; i < data.Length; i++ )
		{
			imageData[i] = palette[data[i]];
			if ( data[i] == transparent ) imageData[i].a = 0;
		}

		return Texture.Create( width, height )
			.WithName( Path )
			.WithData( imageData )
			.WithMips()
			.Finish();
	}

	private (int Width, int Height, int Transparent, byte[] Pixels) ReadPicture( Stream stream, long length )
	{
		if ( length < 8 ) return default;
		bool charset = length == 128 * 128 && file.Equals( "wad/conchars.lmp", StringComparison.OrdinalIgnoreCase );
		bool mark = length == 256 && (file.Equals( "gfx/pop.lmp", StringComparison.OrdinalIgnoreCase )
			|| file.Equals( "gfx/community.lmp", StringComparison.OrdinalIgnoreCase ));
		int width = charset ? 128 : mark ? 16 : 0;
		int height = width;
		if ( width == 0 )
		{
			Span<byte> header = stackalloc byte[8];
			stream.ReadExactly( header );
			width = BinaryPrimitives.ReadInt32LittleEndian( header );
			height = BinaryPrimitives.ReadInt32LittleEndian( header[4..] );
			length -= header.Length;
		}
		long count = (long)width * height;
		if ( width <= 0 || height <= 0 || count > 4096 * 4096 || count > length ) return default;
		var pixels = new byte[(int)count];
		stream.ReadExactly( pixels );
		return (width, height, charset ? 0 : 255, pixels);
	}
}
