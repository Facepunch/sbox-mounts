namespace Quake;

[Hide]
public sealed class CenterMessage : Component
{
	[Property] public Texture Charset { get; set; }
	private TimeSince shown;
	private string message;
	private string[] lines;
	internal bool Ready => message is null || shown >= 0.5f;

	internal void Show( string text )
	{
		if ( text != message ) lines = text.Split( '\n' );
		message = text;
		shown = 0;
	}

	protected override void OnUpdate()
	{
		if ( lines is null || shown >= 2 || Scene.Camera is not { } camera || GetComponent<LevelTransition>() is { Intermission: true } ) return;
		using var painter = camera.BeginOverlay();
		var bounds = painter.Bounds;
		float scale = System.MathF.Min( bounds.Width / 320, bounds.Height / 200 );
		float y = bounds.Top + (lines.Length <= 4 ? bounds.Height * 0.35f : 48 * scale);
		foreach ( var line in lines )
		{
			Glyphs.Draw( painter, Charset, line, new Rect( bounds.Left, y, bounds.Width, 8 * scale ), scale, centered: true );
			y += 8 * scale;
		}
	}
}
