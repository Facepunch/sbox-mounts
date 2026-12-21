using Sandbox.Rendering;

namespace Doom;

public sealed partial class EpisodeEnding
{
	public sealed record CastFrame( string TexturePath, Vector2 Origin, int Tics, bool Flipped, SoundEvent Sound = null );
	public sealed record CastMember( string Name, CastFrame[] Active, CastFrame[] Death, SoundEvent DeathSound, SoundEvent SightSound );
	[Property] public CastMember[] Cast { get; set; }
	private int memberIndex, frameIndex;
	private bool dying;
	private float frameTics;
	private CastFrame currentFrame;
	private Texture castTexture;

	private void DrawCast( Painter painter, Vector2 origin, float scale )
	{
		var member = Cast[memberIndex];
		if ( !dying && Input.Pressed( "attack1" ) )
		{
			dying = true;
			frameIndex = 0;
			frameTics = 0;
			MapAudio.PlayAtListener( member.DeathSound );
		}

		var frames = dying ? member.Death : member.Active;
		frameTics += Time.Delta * 35f;
		while ( frameTics >= frames[frameIndex].Tics )
		{
			frameTics -= frames[frameIndex].Tics;
			if ( ++frameIndex < frames.Length ) continue;
			frameIndex = 0;
			if ( !dying ) continue;
			memberIndex = (memberIndex + 1) % Cast.Length;
			member = Cast[memberIndex];
			MapAudio.PlayAtListener( member.SightSound );
			frames = member.Active;
			dying = false;
		}

		var frame = frames[frameIndex];
		if ( frame != currentFrame )
		{
			currentFrame = frame;
			MapAudio.PlayAtListener( frame.Sound );
			castTexture = Texture.Load( frame.TexturePath, false );
		}
		if ( castTexture is { IsError: false } )
		{
			using var scope = painter.Scope();
			painter.Translate( origin + new Vector2( 160, 170 * 1.2f ) * scale );
			painter.Scale( frame.Flipped ? -scale : scale, scale * 1.2f );
			painter.Texture( castTexture, new Rect( -frame.Origin, new Vector2( castTexture.Width, castTexture.Height ) ), Color.White, FilterMode.Point );
		}

		DrawCaption( painter, member.Name, origin + new Vector2( 160, 180 * 1.2f ) * scale, scale );
	}

	private void DrawCaption( Painter painter, string name, Vector2 center, float scale )
	{
		int width = 0;
		foreach ( char c in name )
		{
			var glyph = Glyph( c );
			width += glyph is { IsError: false } ? glyph.Width : 4;
		}
		DrawText( painter, name, center - Vector2.Right * (width * scale * 0.5f), scale );
	}
}
