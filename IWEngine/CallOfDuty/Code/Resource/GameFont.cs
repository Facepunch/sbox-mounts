using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>Writes with the typeface of the game's own screens. Each letter is cut out of the game's picture of all of them.</summary>
sealed class GameFont( GameMount host, FontFile font )
{
	readonly Dictionary<char, Texture> _letters = [];
	readonly Dictionary<string, Pixels?> _pictures = [];

	/// <summary>The game writes its own letters where Windows had them in 2003.</summary>
	FontGlyph GlyphOf( char letter ) => letter < font.Glyphs.Length ? font.Glyphs[letter] : null;
	float ScaleFor( float size ) => size / font.Height;

	public float Measure( string text, float size ) => text.Sum( x => GlyphOf( x )?.Advance ?? 0 ) * ScaleFor( size );

	/// <param name="size">The height of a line.</param>
	public void Write( Painter painter, string text, float x, float y, float size, Color color )
	{
		float scale = ScaleFor( size );
		foreach ( char letter in text )
		{
			if ( GlyphOf( letter ) is not { } glyph ) continue;
			if ( glyph.Width > 0 && Letter( letter, glyph ) is { } texture )
				painter.Texture( texture, new Rect( x + (glyph.Left - Edge) * scale, y + (font.Height * Baseline - glyph.Top - Edge) * scale, (glyph.Width + Edge * 2) * scale, (glyph.Height + Edge * 2) * scale ), color );
			x += glyph.Advance * scale;
		}
	}

	/// <summary>How far down a line letters stand.</summary>
	const float Baseline = 0.85f;
	/// <summary>Empty space around each letter, so that it doesn't get cut off when it's drawn between pixels.</summary>
	const int Edge = 1;

	Texture Letter( char letter, FontGlyph glyph )
	{
		if ( _letters.TryGetValue( letter, out var texture ) ) return texture;
		if ( !_pictures.TryGetValue( glyph.Picture, out var picture ) )
			_pictures[glyph.Picture] = picture = host.ReadPicture( glyph.Picture ) is { } read ? new Pixels( PixelFormat.Rgba8, read.Width, read.Height, TextureDecoder.ToRgba( read ) ) : null;
		return _letters[letter] = picture is { } whole ? Cut( glyph, whole ) : null;
	}

	static Texture Cut( FontGlyph glyph, Pixels whole )
	{
		int left = (int)MathF.Round( glyph.U0 * whole.Width ), top = (int)MathF.Round( glyph.V0 * whole.Height );
		int wide = glyph.Width + Edge * 2, high = glyph.Height + Edge * 2;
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
