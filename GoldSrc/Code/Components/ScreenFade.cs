namespace GoldSrc.Maps;

public sealed class ScreenFade : MapEntity
{
	[Property] public Color Tint { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Hold { get; set; }
	[Property] public bool FadeIn { get; set; }
	[Property] public bool Modulate { get; set; }
	[Property] public bool OnlyActivator { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;
		if ( !OnlyActivator ) Show();
		else if ( activator.IsValid() && activator.GetComponentInParent<PlayerController>() is {} player )
		{
			using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) Show();
		}
		Fire( OnTrigger, GameObject );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Show()
	{
		if ( Scene.Camera is {} camera && camera.IsValid() )
			camera.GameObject.GetOrAddComponent<ScreenFadeDisplay>().Start( this );
	}
}

[Hide]
public sealed class ScreenFadeDisplay : Component
{
	private Color _tint;
	private float _duration, _hold;
	private bool _fadeIn, _modulate;
	private TimeSince _elapsed;

	internal MapState SourceMap { get; private set; }

	internal void Start( ScreenFade fade )
	{
		SourceMap = fade.Map;
		Start( fade.Tint, fade.Duration, fade.Hold, fade.FadeIn, fade.Modulate );
	}

	internal void Start( Color tint, float duration, float hold, bool fadeIn, bool modulate = false )
	{
		_tint = tint;
		_duration = duration;
		_hold = hold;
		_fadeIn = fadeIn;
		_modulate = modulate;
		_elapsed = 0;
		Enabled = true;
	}

	protected override void OnUpdate()
	{
		float elapsed = _elapsed;
		if ( elapsed >= _duration + _hold )
		{
			Enabled = false;
			return;
		}
		if ( Scene.Camera?.GameObject != GameObject ) return;
		float fraction = _duration == 0 ? 1f : _fadeIn ? (_duration + _hold - elapsed) / _duration : elapsed / _duration;
		float alpha = fraction.Clamp( 0, 1 ) * _tint.a;
		using var painter = Scene.Camera.BeginHud();
		painter.BlendMode = _modulate ? Sandbox.BlendMode.Multiply : Sandbox.BlendMode.Normal;
		painter.Fill = _modulate ? Color.Lerp( Color.White, _tint.WithAlpha( 1 ), alpha ) : _tint.WithAlpha( alpha );
		painter.Rect( new Rect( Vector2.Zero, Scene.Camera.ScreenRect.Size ) );
	}
}

[Hide]
public sealed class LevelFadeIn : Component
{
	protected override void OnUpdate()
	{
		if ( MapState.SoloCampaign )
		{
			var camera = Scene.Camera;
			if ( LoadingScreen.IsVisible || !camera.IsValid() || !Scene.GetAllComponents<PlayerController>().Any() ) return;
			// A map script may already have supplied its own opening fade during loading.
			var display = camera.GameObject.GetOrAddComponent<ScreenFadeDisplay>( false );
			if ( display.SourceMap != GetComponent<MapState>() ) display.Start( Color.Black, 5, 5, true );
		}
		Enabled = false;
	}
}
