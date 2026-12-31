using WorldAtWar.Formats;

namespace WorldAtWar;

/// <summary>Writes with the typeface of the game's own screens. Each letter is cut out of the game's picture of all of them.</summary>
sealed class GameFont( GameMount host, ZoneFont font )
{
	readonly Dictionary<char, Texture> _letters = [];
	byte[] _picture;
	int _width, _height;
	bool _read;

	/// <summary>The largest one, which also looks fine when it's drawn smaller, or null.</summary>
	public static GameFont Find( GameMount host, Dictionary<string, ZoneFont> fonts ) =>
		fonts.Values.Where( x => x.Name.EndsWith( "/extraBigFont", StringComparison.OrdinalIgnoreCase ) && x.Material is not null && x.Glyphs.Count > 0 ).MaxBy( x => x.Height ) is { } font ? new( host, font ) : null;

	float ScaleFor( float size ) => size / font.Height;

	public float Measure( string text, float size ) => text.Sum( x => font.Glyphs.TryGetValue( x, out var glyph ) ? glyph.Advance : 0 ) * ScaleFor( size );

	/// <param name="size">The height of a line.</param>
	public void Write( Painter painter, string text, float x, float y, float size, Color color )
	{
		float scale = ScaleFor( size );
		foreach ( char letter in text )
		{
			if ( !font.Glyphs.TryGetValue( letter, out var glyph ) ) continue;
			if ( glyph.Width > 0 && Letter( letter, glyph ) is { } texture )
				painter.Texture( texture, new Rect( x + (glyph.X - Edge) * scale, y + (font.Height + glyph.Y - Edge) * scale, (glyph.Width + Edge * 2) * scale, (glyph.Height + Edge * 2) * scale ), color );
			x += glyph.Advance * scale;
		}
	}

	/// <summary>Empty space around each letter, so that it doesn't get cut off when it's drawn between pixels.</summary>
	const int Edge = 1;

	Texture Letter( char letter, ZoneGlyph glyph )
	{
		if ( _letters.TryGetValue( letter, out var texture ) ) return texture;
		if ( !_read )
		{
			_read = true;
			if ( font.Material.Textures.Select( x => x.Image ).FirstOrDefault( x => x is not null ) is { } image && host.ReadImage( image ) is { } pixels )
				(_picture, _width, _height) = (TextureDecoder.ToRgba( pixels ), pixels.Width, pixels.Height);
		}
		return _letters[letter] = _picture is null ? null : Cut( glyph );
	}

	Texture Cut( ZoneGlyph glyph )
	{
		int left = (int)MathF.Round( glyph.U0 * _width ), top = (int)MathF.Round( glyph.V0 * _height );
		int wide = glyph.Width + Edge * 2, high = glyph.Height + Edge * 2;
		var data = new byte[wide * high * 4];
		Array.Fill( data, (byte)255 );
		for ( int y = 0; y < high; y++ )
			for ( int x = 0; x < wide; x++ )
			{
				bool inside = x >= Edge && y >= Edge && x < wide - Edge && y < high - Edge && left + x - Edge < _width && top + y - Edge < _height;
				data[(y * wide + x) * 4 + 3] = inside ? _picture[((top + y - Edge) * _width + left + x - Edge) * 4 + 3] : (byte)0;
			}
		return Texture.Create( wide, high ).WithData( data ).Finish();
	}
}
