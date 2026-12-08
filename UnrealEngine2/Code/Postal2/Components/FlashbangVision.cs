using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class FlashbangVision : Component
{
	const float Duration = 7.5f;
	TimeSince elapsed;
	Texture fill, overlay;
	SoundHandle ringing;

	internal void Begin( Texture fill, Texture overlay, SoundFile ring )
	{
		this.fill = fill;
		this.overlay = overlay;
		elapsed = 0;
		ringing?.Stop();
		ringing = ring is null ? null : Sound.PlayFile( ring );
		if ( ringing.IsValid() ) ringing.ListenLocal = true;
	}

	protected override void OnUpdate()
	{
		if ( elapsed >= Duration ) Destroy();
	}

	protected override void OnPreRender()
	{
		var camera = Scene.Camera;
		if ( camera?.GameObject != GameObject ) return;
		var hud = camera.Hud;
		var rect = new Rect( Vector2.Zero, Screen.Size );
		if ( elapsed < 1 ) hud.DrawTexture( fill, rect, Color.White.WithAlpha( 1 - elapsed ) );
		hud.DrawTexture( overlay, rect, Color.White.WithAlpha( (Duration - elapsed).Clamp( 0, 1 ) ) );
	}

	protected override void OnDisabled() => ringing?.Stop();
}
