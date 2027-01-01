namespace IWEngine;

/// <summary>Draws text in a game's own font and its pictures on the screen.</summary>
static class HudBrush
{
	internal static float Measure( IWMount mount, string text, float size ) => mount.Font?.Measure( text, size ) ?? text.Length * size * 0.5f;

	/// <param name="middle">Where the middle of the line is.</param>
	/// <param name="align">0 starts at the place, 1 ends there and 0.5 is around it.</param>
	internal static void Write( Painter hud, IWMount mount, string text, float x, float middle, float size, Color color, float align )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		x -= Measure( mount, text, size ) * align;
		float shadow = MathF.Max( 1, size / 18 );
		if ( mount.Font is { } font )
		{
			font.Write( hud, text, x + shadow, middle - size / 2 + shadow, size, Color.Black.WithAlpha( color.a * 0.8f ) );
			font.Write( hud, text, x, middle - size / 2, size, color );
			return;
		}
		// Text that doesn't fit its box isn't shown at all
		hud.TextStyle = new TextStyle( "Poppins", size * 0.75f ) { FontWeight = 700, Color = color, Alignment = TextFlag.LeftCenter | TextFlag.SingleLine };
		hud.Text( text, new Rect( x, middle - size, Screen.Width, size * 2 ) );
	}

	internal static void Picture( Painter hud, IWMount mount, string name, Rect rect, Color tint )
	{
		if ( mount?.Icons.Load( name ) is { IsValid: true } texture ) hud.Texture( texture, rect, tint );
	}

	internal static void Shade( Painter hud, Rect rect, Color color ) => hud.Texture( Texture.White, rect, color );

	/// <summary>Cut off what is too long.</summary>
	internal static string Fit( IWMount mount, string text, float size, float width )
	{
		if ( Measure( mount, text, size ) <= width ) return text;
		while ( text.Length > 1 && Measure( mount, text + "...", size ) > width ) text = text[..^1];
		return text + "...";
	}
	/// <summary>Fill the screen with a picture that is meant for one of 4 by 3.</summary>
	internal static void Cover( Painter hud, IWMount mount, string name )
	{
		float wide = MathF.Max( Screen.Width, Screen.Height * 4 / 3f ), high = wide * 3 / 4;
		Picture( hud, mount, name, new Rect( (Screen.Width - wide) / 2, (Screen.Height - high) / 2, wide, high ), Color.White );
	}

	internal static void Paragraph( Painter hud, IWMount mount, string text, float x, float y, float wide, float size, Color color )
	{
		var line = "";
		foreach ( var word in text.Split( ' ' ) )
		{
			var longer = line == "" ? word : $"{line} {word}";
			if ( line != "" && Measure( mount, longer, size ) > wide )
			{
				Write( hud, mount, line, x, y, size, color, 0 );
				y += size * 1.1f;
				longer = word;
			}
			line = longer;
		}
		Write( hud, mount, line, x, y, size, color, 0 );
	}
}
