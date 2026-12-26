using Sandbox;
using System;
using System.IO;

namespace ShadowsOfTheEmpire;

internal sealed class JetHud
{
	readonly Texture[] images = new Texture[7];
	readonly BossHud.Glyph[] glyphs, notice, malfunction;

	internal JetHud( Stream exe )
	{
		var buffer = new byte[4096];
		for ( int i = 0; i < images.Length; i++ )
		{
			// DATA14 header +52 slots 12 and 14..19. Slot 13 is empty.
			int id = i == 0 ? 12 : i <= 3 ? 8 + i : 9 + i;
			var pixels = VehicleHud.ReadTiles( exe, id, buffer, out int w, out int h );
			images[i] = Texture.Create( w, h, ImageFormat.RGBA8888 ).WithName( $"sote/jetpack/hud{i}" ).WithData( pixels ).Finish();
		}
		malfunction = BossHud.ReadFonts( exe, "Jetpack Malfunction", 0 );
		notice = BossHud.ReadFonts( exe, "Jetpack", 0 );
		glyphs = BossHud.ReadFonts( exe, "0123456789%" );
	}

	internal void DrawMalfunction( Painter painter, float phase )
	{
		float s = painter.Bounds.Height / 240f;
		float x = painter.Bounds.Width * .5f;
		foreach ( var g in malfunction ) x -= .5f * g.Advance * s;
		var color = new Color32( 255, 128, 0, (byte)((int)((1 - phase) * 510) & 255) );
		foreach ( var g in malfunction )
		{
			if ( g.Image != null )
				painter.Texture( g.Image, new Rect( x + g.X*s, (40+g.Y)*s, g.Image.Width*s, g.Image.Height*s ), color );
			x += g.Advance*s;
		}
	}

	internal void Draw( Painter painter, float fuel, float opacity, bool active, bool thrust, float remaining, ref JetFlight noise, bool swimming, float waterPhase )
	{
		if ( opacity <= 0 ) return;
		float s = painter.Bounds.Height / 240f;
		float right = painter.Bounds.Right;
		void DrawAt( Painter painter, Texture t, float x, float y, Color tint ) =>
			painter.Texture( t, new Rect( right + (x-320)*s, y*s, t.Width*s, t.Height*s ), tint );
		if ( remaining > 0 )
		{
			// Slot 36 at 445C59. Right aligned, with independently varied RGB.
			float x = 284;
			foreach ( var g in notice ) x -= g.Advance;
			var color = new Color( 64 * noise.Roll() / 255, (200 + 55 * noise.Roll()) / 255,
				64 * noise.Roll() / 255, remaining * .5f );
			foreach ( var g in notice )
			{
				DrawAt( painter, g.Image, x + g.X, 172 + g.Y, color );
				x += g.Advance;
			}
		}
		float pulse = noise.Roll();
		DrawAt( painter, images[0], 215, 15, Color.White.WithAlpha( opacity ) );
		if ( swimming )
		{
			// 445954..4459C6. Wet always selects slots 14..16 at 220,48.
			float light = .5f + pulse * .5f;
			var tint = new Color32( (byte)(16 * light), (byte)(255 * light), (byte)(255 * light), 255 );
			DrawAt( painter, images[1 + (int)(waterPhase * 6) % 3], 220, 48, tint );
		}
		else if ( active )
		{
			int frame = (int)(Time.Now * 6) % 3;
			float light = .5f + pulse * .5f;
			DrawAt( painter, images[frame + (thrust ? 4 : 1)], thrust ? 215 : 220, 48, new Color( light, light, light ) );
		}

		// 44579E–4458CB, font 3. The first two color bands have separate alpha rules.
		float red = Math.Clamp( (75-fuel)/42, 0, 1 );
		float green = Math.Clamp( fuel/33, 0, 1 );
		float alpha = fuel > 75 ? opacity * 128/255 : fuel > 5 ? 128f/255 :
			(1-Time.Now%1)*(.5f+.5f*pulse)*200/255;
		int n = (int)fuel;
		float cursor = 243;
		void Glyph( Painter painter, int i )
		{
			var g = glyphs[i];
			DrawAt( painter, g.Image, cursor+g.X+1, 16+g.Y, new Color( red*.2f, green*.2f, 0, alpha ) );
			DrawAt( painter, g.Image, cursor+g.X, 15+g.Y, new Color( red, green, 0, alpha ) );
			cursor += g.Advance;
		}
		if ( n >= 100 ) Glyph( painter, 1 );
		if ( n >= 10 ) Glyph( painter, (n/10)%10 );
		Glyph( painter, n%10 );
		Glyph( painter, 10 );
	}
}
