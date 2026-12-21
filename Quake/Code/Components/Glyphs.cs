using Sandbox.Rendering;

namespace Quake;

internal static class Glyphs
{
	internal static void Draw( Painter painter, Texture atlas, string text, Rect bounds, float scale, bool centered = false )
	{
		float cell = 8 * scale;
		if ( atlas is null || atlas.IsError )
		{
			painter.TextStyle = new TextStyle { FontSize = cell, Color = Color.White, Alignment = centered ? TextFlag.Center : TextFlag.LeftTop };
			painter.Text( text, bounds );
			return;
		}

		float left = centered ? bounds.Center.x - text.Length * cell / 2 : bounds.Left;
		float x = left, y = centered ? bounds.Center.y - cell / 2 : bounds.Top;
		foreach ( char ch in text )
		{
			if ( ch == '\r' ) continue;
			if ( ch == '\n' ) { x = left; y += cell; continue; }
			if ( !centered && x + cell > bounds.Right + 0.01f ) { x = left; y += cell; }
			if ( y + cell > bounds.Bottom + 0.01f ) break;
			if ( ch != ' ' )
			{
				int glyph = ch <= 255 ? ch : '?';
				painter.Fill = Fill.Image( atlas, width: 16 * cell, height: 16 * cell,
					offsetX: -(glyph % 16) * cell, offsetY: -(glyph / 16) * cell, filter: FilterMode.Point );
				painter.Rect( new Rect( x, y, cell, cell ) );
			}
			x += cell;
		}
	}
}
