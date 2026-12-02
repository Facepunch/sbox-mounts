namespace Source1.L4d;

public sealed class HuntingRifle : Firearm, PlayerController.IEvents
{
	// Sandbox binds ToolMenu to the same middle mouse button as the survivor's zoom action.
	[Property, InputAction] public string ZoomButton { get; set; } = "ToolMenu";
	const float ScopedFov = 30;
	float _sightPose;
	float _fromFov = 90;
	TimeSince _zoomChanged;
	Texture _lens;
	bool ShowScope => IsZoomed && HasOwner && !Owner.ThirdPerson;

	float ScopeFov
	{
		get
		{
			var target = IsZoomed ? ScopedFov : 90;
			var t = ((float)_zoomChanged / (IsZoomed ? 0.3f : 0.1f)).Clamp( 0, 1 );
			return float.Lerp( _fromFov, target, t * t * (3 - 2 * t) );
		}
	}

	protected override void Think()
	{
		base.Think();
		if ( !HasOwner || IsDeploying || IsReloading || !Input.Pressed( ZoomButton ) ) return;
		SetZoom( IsZoomed ? 0 : 1 );
		if ( Sounds.Sound( "Default.Zoom", MountContent.OfWeapon( this ) ) is { } sound ) GameObject.PlaySound( sound );
	}

	protected override void SetZoom( int level )
	{
		if ( IsZoomed == (level != 0) ) return;
		_fromFov = ScopeFov;
		_zoomChanged = 0;
		base.SetZoom( level );
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		_sightPose = _sightPose.Approach( IsZoomed ? 1 : 0, Time.Delta / (IsZoomed ? 0.3f : 0.1f) );
		body.Animation.Parameters.TrySet( "holdtype_pose", _sightPose );
	}

	protected override void OnHolstered()
	{
		_sightPose = 0;
		Holder?.Renderer?.Animation.Parameters.TrySet( "holdtype_pose", 0f );
		base.OnHolstered();
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var fov = view.FieldOfView;
		base.ModifyCamera( camera, ref view );
		view.FieldOfView = ZoomedFov( fov, ScopeFov );
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles input )
	{
		if ( IsActive ) input *= ScopeFov / 90;
	}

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
		_lens ??= Texture.Load( "mount://l4d/materials/vgui/hud/scope_sniper_ul.vtf.vtex" );
		if ( !_lens.IsValid() ) return;

		var size = Scene.Camera.ScreenRect.Size;
		var center = size * 0.5f;
		// The four quadrants form a 4:3 image with a circular lens.
		var half = new Vector2( center.y * (4f / 3f), center.y );
		using var scope = painter.Scope();
		painter.Translate( center );
		if ( center.x > half.x )
		{
			painter.Stroke = Stroke.None;
			painter.Fill = Color.Black;
			painter.Rect( new Rect( -center, new Vector2( center.x - half.x, size.y ) ) );
			painter.Rect( new Rect( half.x, -center.y, center.x - half.x, size.y ) );
		}
		painter.BlendMode = BlendMode.Multiply;
		for ( var x = -1; x <= 1; x += 2 )
			for ( var y = -1; y <= 1; y += 2 )
			{
				using var quadrant = painter.Scope();
				painter.Scale( x, y );
				painter.Texture( _lens, new Rect( -half, half ) );
			}
	}
}
