using System;
using Sandbox.Rendering;

namespace GoldSrc.DayOfDefeat;

internal sealed record RoundTimerHud( Texture Panel, Texture[] Digits )
{
	internal static RoundTimerHud Load( DayOfDefeatMount mount )
	{
		if ( mount.FindFile( "sprites/hud_layout.spr" ) is not { } path ||
			GameMount.ReadSpriteFrames( mount.FileSystem.OpenRead( path ) ) is not { Count: > 0 } frames ) return null;
		var atlas = frames[0];
		if ( atlas.Width < 178 || atlas.Height < 132 ) return null;

		// These cells are named hud_timer and timer_num_0 through timer_num_9 in sprites/hud.txt.
		var digits = new Texture[10];
		for ( var digit = 0; digit < digits.Length; digit++ )
		{
			var cell = (digit + 9) % 10;
			digits[digit] = Crop( $"DoD timer digit {digit}", atlas, 114 + (cell % 5) * 13, 95 + (cell / 5) * 19, 12, 18 );
		}

		return new( Crop( "DoD timer panel", atlas, 0, 0, 80, 30 ), digits );
	}

	static Texture Crop( string name, (int Width, int Height, byte[] Pixels) atlas, int x, int y, int width, int height )
	{
		var pixels = new byte[width * height * 4];
		for ( var row = 0; row < height; row++ )
			Array.Copy( atlas.Pixels, ((y + row) * atlas.Width + x) * 4, pixels, row * width * 4, width * 4 );

		return Texture.Create( width, height ).WithName( name ).WithData( pixels ).WithStaticUsage().Finish();
	}

	internal void Draw( CameraComponent camera, int seconds )
	{
		using var hud = camera.BeginHud();
		const int top = 2;
		hud.Texture( Panel, new Rect( 0, top, Panel.Width, Panel.Height ) );

		var minutes = Math.Min( seconds / 60, 99 );
		var remainder = seconds % 60;
		Span<int> numbers = stackalloc[] { minutes / 10, minutes % 10, remainder / 10, remainder % 10 };
		ReadOnlySpan<int> columns = [10, 24, 44, 58];
		for ( var i = 0; i < numbers.Length; i++ )
		{
			var texture = Digits[numbers[i]];
			hud.Texture( texture, new Rect( columns[i], top + 6, texture.Width, texture.Height ) );
		}
	}
}
