namespace CallOfDuty;

// What the holder and everyone else see of the gun
public sealed partial class Gun
{
	/// <summary>From here on a scope is in front of the eye.</summary>
	internal const float ScopeAt = 0.9f;

	float _aim;
	internal override float Aim => _aim;
	internal override bool InScope => _aim > ScopeAt && Kind is { Weapon.Scope: not null };

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( !IsFirstPerson || Kind is not { } kind )
		{
			_aim = 0;
			return;
		}
		_aim = Raise( _aim, IsAiming, kind );
		view.FieldOfView = Zoom( view.FieldOfView, kind, _aim );
	}

	/// <summary>Bring the sights up a bit further, or down.</summary>
	internal static float Raise( float aim, bool up, GunKind kind ) => Math.Clamp( aim + (up ? 1 : -1) * Time.Delta / MathF.Max( 0.05f, up ? kind.Weapon.AimInTime : kind.Weapon.AimOutTime ), 0, 1 );

	/// <summary>Zoom by as much as the game does, from whatever the player's own view is.</summary>
	internal static float Zoom( float view, GunKind kind, float aim ) => MathF.Atan( HalfTan( view ) * HalfTan( MathX.Lerp( GameFov, kind.Weapon.AimFov, aim ) ) / HalfTan( GameFov ) ).RadianToDegree() * 2;

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( Kind is not { } kind ) return;
		if ( InScope ) DrawScope( painter, kind );
		else if ( !IsAiming ) Crosshair.Draw( painter, crosshair, kind, CurrentSpread.x / 2, Scene.Camera );
	}

	internal static void DrawScope( Painter painter, GunKind kind )
	{
		if ( HudPicture.Load( kind.Weapon.ScopePicture ) is not { IsValid: true } quarter ) return;
		var screen = painter.Bounds;
		// The game measures on a screen of 640 by 480, and has a picture of a quarter of the circle
		float half = screen.Height * kind.Weapon.Number( "adsOverlayHeight", 220 ) / 480;
		var middle = new Vector2( screen.Width / 2, screen.Height / 2 );
		painter.Fill = Color.Black;
		painter.Rect( new Rect( 0, 0, middle.x - half + 1, screen.Height ) );
		painter.Rect( new Rect( middle.x + half - 1, 0, screen.Width - middle.x - half + 1, screen.Height ) );
		painter.Rect( new Rect( 0, 0, screen.Width, middle.y - half + 1 ) );
		painter.Rect( new Rect( 0, middle.y + half - 1, screen.Width, screen.Height - middle.y - half + 1 ) );
		for ( int i = 0; i < 4; i++ )
		{
			bool right = (i & 1) != 0, low = (i & 2) != 0;
			painter.Texture( Crosshair.Turned( kind.Weapon.ScopePicture, right, low ) ?? quarter, new Rect( right ? middle.x : middle.x - half, low ? middle.y : middle.y - half, half, half ), Color.White );
		}
		Crosshair.DrawScopeLines( painter, middle, half, kind.Weapon.Scope );
	}
}
