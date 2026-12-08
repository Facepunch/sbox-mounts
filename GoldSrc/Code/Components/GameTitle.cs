namespace GoldSrc.Maps;

[Hide]
public sealed class GameTitle : Component
{
	[Property] public TitleMessage Message { get; set; }
	private HudSprites _sprites;
	private TimeSince _elapsed;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) { Enabled = false; return; }
		var camera = Scene.Camera;
		if ( !camera.IsValid() || LoadingScreen.IsVisible ) return;
		if ( _sprites is null )
		{
			if ( !Scene.GetAllComponents<PlayerController>().Any() ) return;
			if ( GetComponent<MapState>()?.SourceMount is not {} mount ) return;
			_sprites = new( mount, "hud", "title_half", "title_life" );
			_elapsed = 0;
		}

		if ( _elapsed >= Message.Duration ) { Enabled = false; return; }
		var screen = Screen.Size;
		var tier = _sprites.Tier( screen, "title_half" );
		var left = _sprites.Get( tier, "title_half" );
		var right = _sprites.Get( tier, "title_life" );
		if ( left is null || right is null ) { Enabled = false; return; }

		var width = left.Size.x + right.Size.x;
		var x = MessageDisplay.Align( Message.Position.x, width, width, screen.x );
		var y = MessageDisplay.Align( Message.Position.y, left.Size.y, left.Size.y, screen.y );
		var color = Message.Color * (1f - MessageDisplay.FadeBlend( Message, _elapsed ));
		using var painter = camera.BeginHud();
		painter.BlendMode = Sandbox.BlendMode.Lighten;
		left.Draw( painter, new Vector2( x, y ) + left.Size * 0.5f, color );
		right.Draw( painter, new Vector2( x + left.Size.x, y ) + right.Size * 0.5f, color );
	}
}
