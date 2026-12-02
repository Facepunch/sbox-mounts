namespace Source1.Bgt;

internal sealed class ScopeOverlay( string material )
{
	Texture _overlay;

	internal void Draw( Painter painter, CameraComponent camera )
	{
		_overlay ??= MountedEffects.SpriteTexture( material, "bgt" );
		if ( !_overlay.IsValid() || !camera.IsValid() ) return;

		// The texture contains the lower-right quadrant with its reticle at the origin.
		var half = camera.ScreenRect.Size * 0.5f;
		using var scope = painter.Scope();
		painter.Translate( half );
		for ( int x = -1; x <= 1; x += 2 )
			for ( int y = -1; y <= 1; y += 2 )
			{
				using var quadrant = painter.Scope();
				painter.Scale( x, y );
				painter.Texture( _overlay, new Rect( Vector2.Zero, half ) );
			}
	}
}
