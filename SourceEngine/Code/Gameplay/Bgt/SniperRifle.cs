namespace Source1.Bgt;

public sealed class SniperRifle : Firearm
{
	const float ScopedFov = 20;
	float _fromFov = 90;
	float _transition;
	TimeSince _changed;
	readonly ScopeOverlay _overlay = new( "hud/overlays/scope_sniper" );

	public SniperRifle()
	{
		Secondary = SecondaryFires.Zoom;
		SecondaryAutomatic = false;
		ZoomLevels = [ScopedFov];
	}

	float ScopeFov
	{
		get
		{
			var target = IsZoomed ? ScopedFov : 90;
			if ( _transition <= 0 || _changed >= _transition ) return target;
			var t = (float)_changed / _transition;
			return float.Lerp( _fromFov, target, t * t * (3 - 2 * t) );
		}
	}

	protected override void SetZoom( int level )
	{
		if ( IsZoomed == (level != 0) ) return;
		_fromFov = ScopeFov;
		_changed = 0;
		_transition = level == 0 ? 0.2f : 0.1f;
		base.SetZoom( level );
	}

	public override void SecondaryAttack()
	{
		var previous = IsZoomed;
		base.SecondaryAttack();
		if ( previous != IsZoomed ) Sounds.PlayWeaponSound( this, IsZoomed ? "special1" : "special2" );
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var fov = view.FieldOfView;
		base.ModifyCamera( camera, ref view );
		if ( _changed < _transition ) view.FieldOfView = ZoomedFov( fov, ScopeFov );
	}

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
		if ( !ShowScope ) return;
		_overlay.Draw( painter, Scene.Camera );
	}
}
