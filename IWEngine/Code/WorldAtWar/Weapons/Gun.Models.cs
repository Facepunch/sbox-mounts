namespace IWEngine.WorldAtWar;

// What the holder and everyone else see of the gun
public sealed partial class Gun
{
	/// <summary>From here on a scope is in front of the eye.</summary>
	const float ScopeAt = 0.9f;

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
		float time = IsAiming ? kind.Weapon.AimInTime : kind.Weapon.AimOutTime;
		_aim = Math.Clamp( _aim + (IsAiming ? 1 : -1) * Time.Delta / MathF.Max( 0.05f, time ), 0, 1 );
		// Zoom by as much as the game does, from whatever the player's own view is
		float zoom = HalfTan( MathX.Lerp( GameFov, kind.Weapon.AimFov, _aim ) ) / HalfTan( GameFov );
		view.FieldOfView = MathF.Atan( HalfTan( view.FieldOfView ) * zoom ).RadianToDegree() * 2;
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		DrawHeat( painter );
		if ( InScope ) DrawScope( painter );
		else if ( !IsAiming ) base.DrawHud( painter, crosshair );
	}

	void DrawScope( Painter painter )
	{
		if ( Texture.Load( Kind.ScopePath ) is not { IsValid: true } texture ) return;
		var screen = painter.Bounds;
		float side = (screen.Width - screen.Height) / 2;
		painter.Fill = Color.Black;
		painter.Rect( new Rect( 0, 0, side + 1, screen.Height ) );
		painter.Rect( new Rect( screen.Width - side - 1, 0, side + 1, screen.Height ) );
		painter.Texture( texture, new Rect( side, 0, screen.Height, screen.Height ), Color.White );
	}
}
