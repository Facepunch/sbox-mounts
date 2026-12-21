using System;
using Sandbox.Rendering;

namespace Doom;

public sealed partial class EpisodeEnding
{
	[Property] public string Story { get; set; }
	[Property] public string BackdropPath { get; set; }
	[Property] public string StoryMusic { get; set; }
	private readonly Dictionary<char, Texture> glyphs = [];
	private TimeSince stageAge;
	private Texture backdrop;

	private Texture Glyph( char c )
	{
		c = char.ToUpperInvariant( c );
		if ( c is < '!' or > '_' ) return null;
		if ( !glyphs.TryGetValue( c, out var texture ) )
			glyphs[c] = texture = LoadSibling( $"stcfn{(int)c:000}" );
		return texture;
	}

	private void DrawStory( Painter painter )
	{
		int tic = (int)(stageAge * 35);
		int count = stage == Stage.Revealed ? Story.Length : System.Math.Clamp( (tic - 10) / 3, 0, Story.Length );
		if ( Input.Pressed( "use" ) || Input.Pressed( "attack1" ) )
		{
			if ( count == Story.Length && Destination is not null ) ContinueCampaign();
			else if ( count == Story.Length ) stage = Stage.Artwork;
			else { stage = Stage.Revealed; count = Story.Length; }
		}
		if ( stage == Stage.Artwork || (Destination is null && Cast is not { Length: > 0 } && tic >= 10 + Story.Length * 3 + 250) )
		{
			stage = Stage.Artwork;
			stageAge = 0;
			GetComponentInParent<MapMusic>()?.Play( Music );
			count = Story.Length;
		}

		var bounds = painter.Bounds;
		float scale = System.MathF.Min( bounds.Width / 320, bounds.Height / 240 );
		if ( scale <= 0 ) return;
		painter.Fill = Color.Black;
		painter.Rect( bounds );
		if ( BackdropPath is not null ) backdrop ??= Texture.Load( BackdropPath, false );
		if ( backdrop is { IsError: false, Width: > 0, Height: > 0 } )
		{
			var tile = new Vector2( backdrop.Width, backdrop.Height * 1.2f ) * scale;
			for ( float y = 0; y < bounds.Height; y += tile.y )
				for ( float x = 0; x < bounds.Width; x += tile.x )
					painter.Texture( backdrop, new Rect( x, y, tile.x, tile.y ), Color.White, FilterMode.Point );
		}
		var start = bounds.Center - new Vector2( 150, 90 * 1.2f ) * scale;
		DrawText( painter, Story.AsSpan( 0, count ), start, scale );
	}

	private void DrawText( Painter painter, ReadOnlySpan<char> text, Vector2 start, float scale )
	{
		var pen = start;
		foreach ( char c in text )
		{
			if ( c == '\n' ) { pen.x = start.x; pen.y += 11 * 1.2f * scale; continue; }
			if ( Glyph( c ) is not { IsError: false } glyph ) { pen.x += 4 * scale; continue; }
			painter.Texture( glyph, new Rect( pen, new Vector2( glyph.Width, glyph.Height * 1.2f ) * scale ), Color.White, FilterMode.Point );
			pen.x += glyph.Width * scale;
		}
	}
}
