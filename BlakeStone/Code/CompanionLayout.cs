using System;

namespace BlakeStone;

// cl_wolf3d_hud companionLayout and freeRect with the stock native HUD bounds.
internal readonly record struct HudBox( float X, float Y, float W, float H )
{
	internal bool Overlaps( HudBox b ) => X < b.X + b.W && X + W > b.X && Y < b.Y + b.H && Y + H > b.Y;
}

internal readonly record struct CompanionLayout( HudBox Keys, HudBox Feedback, HudBox Message )
{
	internal static CompanionLayout Place( float width, float height, float keyWidth, float noticeHeight,
		bool message, int offsetX = 0, int offsetY = 0 )
	{
		float u = height / 480, gap = 6 * u, scale = Math.Min( 2.5f, u );
		Span<HudBox> blocked = stackalloc HudBox[7];
		blocked[0] = new( 16 * u, 432 * u, 102 * u, 36 * u );
		blocked[1] = new( width - 150 * u, 432 * u, 136 * u, 36 * u );
		blocked[2] = new( width - 82 * u, 432 * u, 72 * u, 36 * u );
		blocked[3] = new( width * .28f, height * .54f, width * .44f, height * .46f );
		int count = 4;
		float x = blocked[0].X, baseline = blocked[0].Y - gap + offsetY;
		HudBox Free( HudBox preferred, Span<HudBox> bounds )
		{
			if ( preferred.W > width - 8 || preferred.H > height - 8 ) return default;
			for ( int i = -1; i < count * 2; i++ )
			{
				var r = preferred;
				if ( i >= 0 )
				{
					var b = bounds[i / 2];
					r = r with { Y = i % 2 == 0 ? b.Y - r.H - gap : b.Y + b.H + gap };
				}
				if ( r.X < 0 || r.Y < 0 || r.X + r.W > width || r.Y + r.H > height ) continue;
				bool fits = true;
				foreach ( var b in bounds[..count] )
					if ( r.Overlaps( b ) ) { fits = false; break; }
				if ( fits ) return bounds[count++] = r;
			}
			return default;
		}
		var keys = keyWidth > 0 ? Free( new( x + offsetX, baseline - 24 * u, Math.Max( 122 * u, keyWidth ), 24 * u ), blocked ) : default;
		if ( keys.W > 0 ) baseline = keys.Y - gap;
		var feedback = noticeHeight > 0 ? Free( new( x, baseline - noticeHeight, Math.Min( 240 * u, width - 32 ), noticeHeight ), blocked ) : default;
		var info = message ? Free( new( x, baseline - 37 * scale, 109 * scale, 37 * scale ), blocked ) : default;
		return new( keys, feedback, info );
	}
}
