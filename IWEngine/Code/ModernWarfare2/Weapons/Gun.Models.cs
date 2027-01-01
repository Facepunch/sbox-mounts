namespace IWEngine.ModernWarfare2;

// What the holder and everyone else see of the gun
public sealed partial class Gun
{
	/// <summary>From here on a scope is in front of the eye.</summary>
	internal const float ScopeAt = 0.9f;

	float _aim;
	internal override float Aim => _aim;
	internal override bool InScope => _aim > ScopeAt && Kind is { } kind && (kind.Weapon.Scope is not null || kind.HasScreen);

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( !IsFirstPerson || Kind is not { } kind )
		{
			_aim = 0;
			return;
		}
		_aim = Raise( _aim, IsAiming, kind, Match.Has( Owner, Perks.QuickDraw ) ? 1 / Perks.AimLess : 1 );
		TendLock();
		view.FieldOfView = Zoom( view.FieldOfView, kind, _aim );
	}

	/// <summary>Bring the sights a bit closer to the eye, or take them down.</summary>
	internal static float Raise( float aim, bool up, GunKind kind, float quicker = 1 ) => Math.Clamp( aim + (up ? quicker : -1) * Time.Delta / MathF.Max( 0.05f, up ? kind.Weapon.AimInTime : kind.Weapon.AimOutTime ), 0, 1 );

	/// <summary>Zoom by as much as the game does, from whatever the player's own view is.</summary>
	internal static float Zoom( float view, GunKind kind, float aim ) => MathF.Atan( HalfTan( view ) * HalfTan( MathX.Lerp( GameFov, kind.Weapon.AimFov, aim ) ) / HalfTan( GameFov ) ).RadianToDegree() * 2;

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( Kind is not { } kind ) return;
		if ( InScope ) DrawScope( painter, kind );
		DrawLock( painter );
		if ( InScope ) return;
		if ( !IsAiming ) Crosshair.Draw( Mount, painter, crosshair, kind.Reticle, CurrentSpread.x / 2, Scene.Camera, Match.AimsAtFoe ? new Color( 1, 0.2f, 0.15f ) : Color.White );
	}

	internal static void DrawScope( Painter painter, GunKind kind )
	{
		if ( kind.HasScreen )
		{
			DrawScreen( painter );
			return;
		}
		if ( Texture.Load( kind.ScopePath ) is not { IsValid: true } texture ) return;
		var screen = painter.Bounds;
		float side = (screen.Width - screen.Height) / 2;
		painter.Fill = Color.Black;
		painter.Rect( new Rect( 0, 0, side + 1, screen.Height ) );
		painter.Rect( new Rect( screen.Width - side - 1, 0, side + 1, screen.Height ) );
		painter.Texture( texture, new Rect( side, 0, screen.Height, screen.Height ), Color.White );
	}

	/// <summary>A plain viewfinder: the sky and ground in green, with brackets around what's in the middle.</summary>
	static void DrawScreen( Painter painter )
	{
		var screen = painter.Bounds;
		float height = screen.Height * 0.8f, width = height * 4 / 3, left = (screen.Width - width) / 2, top = (screen.Height - height) / 2;
		painter.Fill = Color.Black;
		painter.Rect( new Rect( 0, 0, screen.Width, top ) );
		painter.Rect( new Rect( 0, top + height, screen.Width, top ) );
		painter.Rect( new Rect( 0, top, left, height ) );
		painter.Rect( new Rect( left + width, top, left, height ) );
		painter.Fill = new Color( 0.1f, 0.6f, 0.2f, 0.25f );
		painter.Rect( new Rect( left, top, width, height ) );
		painter.Fill = new Color( 0.6f, 1, 0.65f, 0.9f );
		float box = height * 0.16f, arm = box * 0.5f, thin = MathF.Max( 2, screen.Height / 360 );
		foreach ( var (x, y) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) } )
		{
			float cx = screen.Width / 2 + x * box, cy = screen.Height / 2 + y * box;
			painter.Rect( new Rect( x < 0 ? cx : cx - arm, cy, arm, thin ) );
			painter.Rect( new Rect( cx, y < 0 ? cy : cy - arm, thin, arm ) );
		}
	}
}
