using System;
using Sandbox;

namespace SourceEngine2.CounterStrike2;

static class Source2Keypad
{
	private const string Code = "7355608";

	public static Transform Placement => new( new Vector3( 2.34f, -0.46f, 1.25f ), Rotation.From( 90, 0, 0 ) );

	public static string Typed( int presses ) => Code[..Math.Clamp( presses, 0, Code.Length )].PadRight( Code.Length, '*' );

	public static TextRenderer Screen( GameObject parent )
	{
		var go = new GameObject( parent, true, "Screen" );
		go.LocalTransform = Placement;
		var text = go.AddComponent<TextRenderer>();
		text.Text = Typed( Code.Length );
		text.FontFamily = "Consolas";
		text.FontSize = 64;
		text.Scale = 0.01f;
		text.Color = new Color( 0.05f, 0.07f, 0.03f );
		return text;
	}
}
