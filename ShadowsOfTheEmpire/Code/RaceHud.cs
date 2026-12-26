using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// DATA17 header +52 is the slot table. 49D02C resolves AA000001 at
// slot 38 and AA000002 at slots 39..49 through 6F2BE0. VehicleHud
// already owns those decoded CI4 images for the current installation.
internal static class RaceHud
{
	internal static void Draw( int[] ranks, int[] states, float[] rolls, bool flash )
	{
		if ( ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ||
			Game.ActiveScene?.Camera is not {} camera || !camera.IsValid() ||
			Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount mount ) return;
		var bank = mount.Instruments();
		using var painter = camera.BeginHud();
		float scale = painter.Bounds.Height / 240f;
		float left = (painter.Bounds.Width - 320 * scale) / 2;
		void DrawAt( Painter p, Texture image, int x, int y, Color32 tint ) =>
			p.Texture( image, new Rect( left + x * scale, y * scale, image.Width * scale, image.Height * scale ), tint );

		DrawAt( painter, bank.RaceSprite( 1 ), 32, 16, new Color32( 0, 0, 255, 64 ) );
		var marker = bank.RaceSprite( 2 );
		// 434BD5 assigns slot 49-index. 47A290 draws ascending slot
		// numbers, leaving the player's marker above overlapping rivals.
		for ( int i = 10; i >= 0; --i )
		{
			if ( states[i] == 6 ) continue;
			double progress = ranks[i] * (double)1.0416667461395264f;
			int x = (int)(36 + 248 * progress * .01);
			// 435E51 decomposes the matrix into Bike +08..+1C. Its
			// last value is bank angle in degrees, independent of altitude.
			int y = i == 0 ? 17 : Math.Clamp( (int)(17 + .1 * rolls[i]), 13, 21 );
			// 434E8B tests state 4 even before the player case. The
			// simulation toggles 6EFB24 on each update, not each render.
			bool orange = states[i] == 4;
			if ( !flash && (orange || i != 0 && (float)progress > 90) ) continue;
			var tint = orange ? new Color32( 255, 128, 20, 255 ) :
				i == 0 ? new Color32( 20, 255, 20, 255 ) : new Color32( 255, 20, 20, 255 );
			DrawAt( painter, marker, x, y, tint );
		}
	}
}
