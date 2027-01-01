namespace IWEngine;

/// <summary>
/// Writes with the typeface of a game's own screens. When there are several sizes of it, this takes the one that fits best.
/// Each letter is cut out of the game's picture of all of them.
/// </summary>
/// <param name="fonts">From small to large.</param>
/// <param name="baseline">How far down a line letters stand.</param>
sealed class GameFont( IWMount host, FontFile[] fonts, float baseline )
{
	/// <summary>Empty space around each letter, so that it doesn't get cut off when it's drawn between pixels.</summary>
	const int Edge = 1;

	readonly Dictionary<(int, char), Texture> _letters = [];
	readonly Dictionary<string, Pixels?> _pictures = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The smallest one that doesn't have to be made bigger.</summary>
	int FontFor( float size )
	{
		int found = Array.FindIndex( fonts, x => x.Height >= size );
		return found < 0 ? fonts.Length - 1 : found;
	}

	public float Measure( string text, float size )
	{
		var font = fonts[FontFor( size )];
		return text.Sum( x => font.Letters.TryGetValue( x, out var letter ) ? letter.Advance : 0 ) * size / font.Height;
	}

	/// <param name="size">The height of a line.</param>
	public void Write( Painter painter, string text, float x, float y, float size, Color color )
	{
		int which = FontFor( size );
		var font = fonts[which];
		float scale = size / font.Height;
		foreach ( char sign in text )
		{
			if ( !font.Letters.TryGetValue( sign, out var letter ) ) continue;
			if ( letter.Width > 0 && Cut( which, sign, letter ) is { } texture )
				painter.Texture( texture, new Rect( x + (letter.Left - Edge) * scale, y + (font.Height * baseline + letter.Top - Edge) * scale, (letter.Width + Edge * 2) * scale, (letter.Height + Edge * 2) * scale ), color );
			x += letter.Advance * scale;
		}
	}

	Texture Cut( int font, char sign, FontGlyph letter )
	{
		if ( _letters.TryGetValue( (font, sign), out var texture ) ) return texture;
		var name = letter.Picture ?? fonts[font].Picture;
		if ( !_pictures.TryGetValue( name, out var picture ) )
			_pictures[name] = picture = host.ReadPicture( name ) is { } read ? new Pixels( PixelFormat.Rgba8, read.Width, read.Height, TextureDecoder.ToRgba( read ) ) : null;
		return _letters[(font, sign)] = picture is { } whole ? Cut( letter, whole ) : null;
	}

	static Texture Cut( FontGlyph letter, Pixels whole )
	{
		int left = (int)MathF.Round( letter.U0 * whole.Width ), top = (int)MathF.Round( letter.V0 * whole.Height );
		int wide = letter.Width + Edge * 2, high = letter.Height + Edge * 2;
		var data = new byte[wide * high * 4];
		Array.Fill( data, (byte)255 );
		for ( int y = 0; y < high; y++ )
			for ( int x = 0; x < wide; x++ )
			{
				bool inside = x >= Edge && y >= Edge && x < wide - Edge && y < high - Edge && left + x - Edge < whole.Width && top + y - Edge < whole.Height;
				data[(y * wide + x) * 4 + 3] = inside ? whole.Data[((top + y - Edge) * whole.Width + left + x - Edge) * 4 + 3] : (byte)0;
			}
		return Texture.Create( wide, high ).WithData( data ).Finish();
	}
}
