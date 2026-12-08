using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Rifle : Firearm, PlayerController.IEvents
{
	[Property] public Texture Corner { get; set; }
	[Property] public Texture Reticle { get; set; }
	[Property] public SoundFile ZoomSound { get; set; }
	[Property] public float EnterTime { get; set; }
	[Property] public float ExitTime { get; set; }
	[Property] public float ProjectileSpeed { get; set; }
	[Property] public float ProjectileLife { get; set; }
	[Property] public Vector3 AimDeviation { get; set; }

	bool entering;
	float zoom;
	TimeSince scopeEntered;
	System.IDisposable movementInput;

	void ScopedMovement()
	{
		if ( !IsActive || Holder is not PlayerController { IsProxy: false, UseInputControls: true } player ) return;
		Input.Clear( "jump" );
		if ( !string.IsNullOrWhiteSpace( player.AltMoveButton ) )
			Input.SetAction( player.AltMoveButton, player.RunByDefault );
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles input )
	{
		if ( IsActive && zoom > 0 ) input *= zoom / 90;
	}

	public override bool CanPrimaryAttack() => !entering && (zoom == 0 || Fade <= 100f / 255) && base.CanPrimaryAttack();
	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		SetFireAnimationSpeed();
		Launch( AimRay.Forward, zoom > 0 || CatAttached );
		TimeSinceShoot = 0;
		if ( CatAttached ) FireCatShot();
		else ShootEffects();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 aim, bool steady )
	{
		if ( !IsHeld || !IsActive || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		var axes = Rotation.LookAt( aim );
		float spread = Holder is PlayerController ? (steady ? AimDeviation.y : AimDeviation.x) : AimDeviation.z;
		var direction = aim + (axes.Right * Game.Random.Float( -0.5f, 0.5f ) + axes.Up * Game.Random.Float( -0.5f, 0.5f )) * spread;
		var bullet = new GameObject( true, "Rifle bullet" ) { NetworkMode = NetworkMode.Never, WorldPosition = ProjectileOrigin( axes ) };
		bullet.AddComponent<RifleBullet>().Launch( this, Attacker, direction.Normal );
	}

	// Only the host traces the projectile, so the firing client needs its impact too.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void ProjectileImpact( ShotEffect shot ) => OnShootEffects( shot );

	public override bool CanSecondaryAttack() => !entering && (zoom == 0 ? HasPrimaryAmmo() : Fade <= 100f / 255)
		&& Holder is PlayerController { IsOnGround: true } && base.CanSecondaryAttack();
	float Fade => (1 - (float)scopeEntered / 1.4f).Clamp( 0, 1 );

	public override void SecondaryAttack()
	{
		if ( zoom > 0 ) EndScope();
		else
		{
			entering = true;
			movementInput ??= Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, ScopedMovement, nameof( Rifle ), "Scoped movement" );
		}
		SetNextFire( entering ? EnterTime : ExitTime );
		if ( !ViewModel.IsValid() ) return;
		SetViewVisible( true );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( entering ? "b_zoom_in" : "b_zoom_out" );
	}

	protected override void Think()
	{
		base.Think();
		if ( entering && NextSecondaryFire <= 0 )
		{
			entering = false;
			zoom = 15;
			scopeEntered = 0;
			SetViewVisible( false );
		}
		if ( zoom == 0 || Input.MouseWheel.y == 0 ) return;
		float next = (zoom - System.Math.Sign( Input.MouseWheel.y ) * 5).Clamp( 5, 30 );
		Input.MouseWheel = default;
		if ( next == zoom ) return;
		zoom = next;
		PlayHolderSound( ZoomSound );
	}

	protected override void OnCatChanged( int previous, int current )
	{
		if ( previous > 0 && current == 0 ) EndScope();
		base.OnCatChanged( previous, current );
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( zoom > 0 ) SetViewVisible( false );
	}

	void SetViewVisible( bool visible )
	{
		if ( ViewModel?.GetComponent<FirearmView>() is not { } view ) return;
		view.Renderer.RenderOptions.Overlay = visible;
		if ( view.Cat.IsValid() ) view.Cat.RenderOptions.Overlay = visible;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( zoom == 0 ) return;
		view.FieldOfView = camera.FovAxis == CameraComponent.Axis.Horizontal ? zoom : Screen.CreateVerticalFieldOfView( zoom, camera.ScreenRect.Height / camera.ScreenRect.Width );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( zoom == 0 ) base.DrawCrosshair( painter, center );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( zoom == 0 || !Scene.Camera.IsValid() ) return;
		var size = Scene.Camera.ScreenRect.Size;
		var half = new Vector2( size.y * 2 / 3, size.y / 2 );
		using var scope = painter.Scope();
		painter.Translate( size / 2 );
		painter.Stroke = Stroke.None;
		painter.Fill = Color.Black;
		float bar = size.x / 2 - half.x + 10;
		if ( bar > 0 )
		{
			painter.Rect( new Rect( -size / 2, new Vector2( bar, size.y ) ) );
			painter.Rect( new Rect( half.x - 10, -half.y, bar, size.y ) );
		}
		painter.Fill = Color.White;
		for ( int x = -1; x <= 1; x += 2 )
			for ( int y = -1; y <= 1; y += 2 )
			{
				using var quadrant = painter.Scope();
				painter.Scale( x, y );
				painter.Texture( Corner, new Rect( Vector2.Zero, half ) );
			}
		// The source crosshair artwork is offset by ten pixels at its reference width of 1024.
		painter.Texture( Reticle, new Rect( -half + Vector2.One * (20 * half.x / 1024), half * 2 ) );
		painter.Fill = Color.Black.WithAlpha( Fade );
		painter.Rect( new Rect( -size / 2, size ) );
	}

	void EndScope()
	{
		entering = false;
		zoom = 0;
		movementInput?.Dispose();
		movementInput = null;
	}

	protected override void OnDisabled()
	{
		EndScope();
		base.OnDisabled();
	}

	protected override void OnHolstered()
	{
		EndScope();
		base.OnHolstered();
	}
}
