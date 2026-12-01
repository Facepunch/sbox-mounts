namespace Source1.JabroniBrawl;

public abstract class ScopedRifle : BulletWeapon
{
	protected abstract string ScopeTexture { get; }
	protected abstract float HipSpread { get; }
	Texture _scopeTint;

	protected ScopedRifle()
	{
		Secondary = SecondaryFires.Zoom;
		// The scope flag changes the HUD and accuracy while preserving the player's camera FOV.
		ZoomLevels = [90];
		TracerFrequency = 1;
	}

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => IsZoomed ? Vector2.Zero : SpreadDegrees( HipSpread );

	bool ShowScope => IsZoomed && HasOwner && !Owner.ThirdPerson;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel.IsValid() ) ViewModel.Tags.Set( "sniper_scoped", ShowScope );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !ShowScope ) base.DrawCrosshair( painter, center );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !ShowScope || !Scene.Camera.IsValid() ) return;

		_scopeTint ??= Texture.Load( $"mount://{Mount.GameId}/materials/hud/{ScopeTexture}.vtf.vtex" );
		if ( !_scopeTint.IsValid() ) return;

		using var scope = painter.Scope();
		painter.BlendMode = BlendMode.Multiply;
		painter.Texture( _scopeTint, new Rect( Vector2.Zero, Scene.Camera.ScreenRect.Size ) );
	}
}
