using PerfectDark.Formats;

namespace PerfectDark;

/// <summary>One numbered texture from the ROM's texture list.</summary>
internal sealed class TextureLoader( int index ) : ResourceLoader<GameMount>
{
	protected override object Load() => Loading.Try( Path, Build );

	object Build()
	{
		PdImage image;
		try
		{
			image = Host.Textures?.Decode( index );
		}
		catch ( InvalidDataException e )
		{
			Log.Warning( e.Message );
			return null;
		}

		if ( image is null ) return null;

		return Texture.Create( image.Width, image.Height )
			.WithName( Path )
			.WithData( image.Rgba )
			.WithMips()
			.Finish();
	}
}

/// <summary>One of the game's fonts as a picture of all its characters, sixteen to a row from the space.</summary>
internal sealed class FontLoader( int offset, int size ) : ResourceLoader<GameMount>
{
	protected override object Load() => Loading.Try( Path, Build );

	object Build()
	{
		PdImage sheet;
		try
		{
			sheet = PdFont.Read( Host.Rom.Bytes, offset, size ).Sheet( out _, out _ );
		}
		catch ( InvalidDataException e )
		{
			Log.Warning( $"{Path}: {e.Message}" );
			return null;
		}

		// No smaller copies: these are a few pixels high and are meant to be drawn as they are.
		return Texture.Create( sheet.Width, sheet.Height )
			.WithName( Path )
			.WithData( sheet.Rgba )
			.Finish();
	}
}
