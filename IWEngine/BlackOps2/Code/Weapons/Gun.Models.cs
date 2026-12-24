namespace BlackOps2;

// What the holder and everyone else see of the gun
public sealed partial class Gun
{
	/// <summary>The view the game's guns are made for, across a 4:3 screen.</summary>
	internal const float GameFov = 65;
	/// <summary>From here on a scope is in front of the eye.</summary>
	const float ScopeAt = 0.9f;

	float _aim;
	/// <summary>How far the sights are up, from 0 to 1.</summary>
	internal float Aim => _aim;
	internal bool InScope => _aim > ScopeAt && Kind is { Weapon.Scope: not null };
	/// <summary>The holder has raised it before, so there is no need to show it off again.</summary>
	bool _raised;

	GunView View => ViewModel.IsValid() ? ViewModel.GetComponent<GunView>() : null;

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || !IsLocal || Kind is not { } kind ) return;
		var view = new GameObject( GameObject, true, "View" );
		view.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		view.Tags.Add( "firstperson", "viewmodel" );
		var renderer = view.AddComponent<SkinnedModelRenderer>( false );
		renderer.UseAnimGraph = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		var model = view.AddComponent<GunView>();
		model.Renderer = renderer;
		ViewModel = view;
		model.Start( this, kind, !_raised );
		DeployTime = _raised ? kind.Weapon.RaiseTime : kind.Weapon.FirstRaiseTime;
		SetNextPrimaryFire( DeployTime );
		_raised = true;
	}

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( !HolderRenderer.IsValid() || Kind is not { } kind ) return;
		var world = new GameObject( HolderRenderer.GetBoneObject( HoldBone ) ?? GameObject, true, "World" );
		world.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		// The game's hand is on the grip, s&box's inside the palm
		world.LocalPosition = new Vector3( 0, 0, 0 );
		var model = world.AddComponent<GunBody>();
		var muzzle = new GameObject( world, true, "Muzzle" ) { LocalTransform = kind.WorldMuzzle };
		model.MuzzleGameObject = muzzle;
		model.EjectBrass = null;
		model.Start( kind );
		model.Renderer = world.AddComponent<SkinnedModelRenderer>( false );
		WorldModel = world;
		_ = Show( model.Renderer, kind );
	}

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

	internal static float HalfTan( float degrees ) => MathF.Tan( degrees.DegreeToRadian() / 2 );

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		View?.Place( camera, view );
		if ( IsKnifing ) _knife.Place( camera, view );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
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
