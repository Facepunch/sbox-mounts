using System;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount
{
	readonly Dictionary<(string, Mdl.LightingFlags), WeakReference<Texture>> studioTextures = new();

	internal override Texture ResolveStudioTexture( in Mdl.TextureData texture )
	{
		// Shared skins are referenced by a four-pixel stub in the Studio texture table.
		if ( texture.Width != 4 || texture.Height != 1 ) return null;
		var name = texture.Name;
		if ( !name.StartsWith( '#' ) ) return null;

		var flags = texture.Flags & (Mdl.LightingFlags.Masked | Mdl.LightingFlags.NoMips);
		var key = (name, flags);
		if ( studioTextures.TryGetValue( key, out var weak ) && weak.TryGetTarget( out var cached ) && cached.IsValid )
			return cached;

		var path = FindFile( $"models/texture/{name}" );
		if ( path is null ) return null;
		var data = ReadContent( path );

		// Nexon's shared BMPs are uncompressed 8-bit indices with a BGRA palette.
		const int paletteStart = 54;
		if ( data.Length < paletteStart + 1024 || data[0] != 'B' || data[1] != 'M' ||
			BitConverter.ToInt32( data, 14 ) != 40 || BitConverter.ToInt16( data, 28 ) != 8 ||
			BitConverter.ToInt32( data, 30 ) != 0 ) return null;

		int offset = BitConverter.ToInt32( data, 10 );
		int width = BitConverter.ToInt32( data, 18 );
		int height = BitConverter.ToInt32( data, 22 );
		if ( offset < paletteStart + 1024 || width is <= 0 or > 8192 || height is <= 0 or > 8192 ) return null;
		int stride = (width + 3) & ~3;
		if ( offset > data.Length - stride * height ) return null;

		var palette = new byte[768];
		for ( int i = 0; i < 256; i++ )
		{
			palette[i * 3] = data[paletteStart + i * 4 + 2];
			palette[i * 3 + 1] = data[paletteStart + i * 4 + 1];
			palette[i * 3 + 2] = data[paletteStart + i * 4];
		}

		bool masked = (flags & Mdl.LightingFlags.Masked) != 0;
		var builder = Texture.Create( width, height ).WithPixelSource( pixels =>
		{
			for ( int y = 0; y < height; y++ )
			{
				var row = data.AsSpan( offset + (height - 1 - y) * stride, width );
				Bsp.MipTex.WriteRgba( row, palette, masked, pixels.Slice( y * width * 4, width * 4 ) );
			}
		} );
		if ( (flags & Mdl.LightingFlags.NoMips) == 0 ) builder = builder.WithMips();
		var result = builder.Finish();
		studioTextures[key] = new( result );
		return result;
	}
}
