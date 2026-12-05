namespace IdTech3.jedi;

public abstract partial class JediWeapon
{
	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || !Owner.IsValid() )
			return;
		ViewModel = CreateModel( GameObject, true );
	}

	protected override void CreateWorldModel()
	{
		if ( WorldModel.IsValid() || !HolderRenderer.IsValid() )
			return;
		WorldModel = CreateModel( HolderRenderer.GetBoneObject( HoldBone ) ?? GameObject, false );
	}

	private GameObject CreateModel( GameObject parent, bool firstPerson )
	{
		var go = new GameObject( parent, false, Definition.Title );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = PickupModel;
		renderer.UseAnimGraph = false;
		var model = go.AddComponent<BaseWeaponModel>();
		model.Renderer = renderer;
		var muzzle = new GameObject( go, true, "Muzzle" );
		var bounds = renderer.Model.Bounds;
		muzzle.LocalPosition = new Vector3( bounds.Maxs.x, bounds.Center.y, bounds.Center.z );
		model.MuzzleGameObject = muzzle;
		if ( firstPerson )
		{
			go.Flags |= GameObjectFlags.Absolute;
			go.Tags.Add( "firstperson", "viewmodel" );
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}
		go.Enabled = true;
		return go;
	}

	private JediWeaponMotion motion;
	private JediWeaponMotion Motion
	{
		get
		{
			if ( !Owner.IsValid() )
				return null;
			if ( motion.IsValid() && motion.Controller == Owner )
				return motion;
			motion = Owner.GetComponentsInChildren<JediWeaponMotion>( true ).FirstOrDefault();
			if ( motion.IsValid() )
				return motion;
			var go = new GameObject( Owner.GameObject, true, "Jedi weapon motion" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			motion = go.AddComponent<JediWeaponMotion>();
			motion.Controller = Owner;
			return motion;
		}
	}

	private JediWeaponFireAnimation fireAnimation;
	private bool fireAnimationLoaded;
	private TimeSince fireAnimationAge = 10;
	public JediWeaponFireAnimation FireAnimation
	{
		get
		{
			EnsureFireAnimation();
			return fireAnimation;
		}
	}
	private void EnsureFireAnimation()
	{
		if ( !fireAnimationLoaded && Sandbox.Mounting.Directory.Get( "jediacademy" ) is JediAcademyMount mount )
		{
			fireAnimation = JediWeaponFireAnimation.Load( mount, WeaponId );
			fireAnimationLoaded = true;
		}
	}
	public Transform GetViewWeaponTransform( Transform view, float fov = 90 )
	{
		var state = Motion;
		var angles = JediWeaponMotion.SwayAngles( Time.Now, state?.Speed ?? 0, state?.BobCycle ?? 0 );
		var position = view.PointToWorld( ViewModelOffset ) + Vector3.Up * JediWeaponMotion.LandingOffset( state?.LandingAge ?? 10, state?.LandingChange ?? 0 )
			+ view.Rotation.Up * JediWeaponMotion.FovOffset( fov );
		EnsureFireAnimation();
		var basis = new Transform( position, (view.Rotation.Angles() + angles).ToRotation() );
		return basis.ToWorld( fireAnimation?.Sample( fireAnimationAge ) ?? global::Transform.Zero );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( !ViewModel.IsValid() )
			return;
		// The mounted world mesh supplies a usable view without inventing MD3 tag/hand animation.
		ViewModel.WorldTransform = GetViewWeaponTransform( view.Transform, view.FieldOfView );
		ViewModel.Enabled = !zoomed;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( chargeSound != null )
			chargeSound.Position = PresentationMuzzle().Position;
		if ( GetComponent<SkinnedModelRenderer>( true ) is { } loose )
		{
			if ( !IsHeld )
				loose.RenderOptions.Game = true;
			loose.Enabled = !IsHeld;
		}
	}

	protected override bool OnDrop()
	{
		var position = WorldPosition;
		var velocity = Vector3.Up * 50;
		if ( Owner is { IsValid: true } owner )
		{
			var eye = owner.EyePosition;
			var forward = Rotation.From( owner.EyeAngles ).Forward;
			var clearance = Scene.Trace.Ray( eye, eye + forward * 48 )
				.IgnoreGameObjectHierarchy( owner.GameObject ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger" ).Run();
			position = clearance.Hit ? clearance.EndPosition - forward * 4 : eye + forward * 48;
			velocity = owner.Velocity + forward * 200 + Vector3.Up * 100;
		}

		if ( !base.OnDrop() )
			return false;

		WorldPosition = position;
		Transform.ClearInterpolation();
		if ( GetComponent<Rigidbody>( true ) is { } body )
		{
			body.Velocity = velocity;
			body.AngularVelocity = Vector3.Random * 8;
		}
		return true;
	}

	protected override void OnDisabled()
	{
		chargeSound?.Stop();
		chargeSound = null;
		base.OnDisabled();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost && hostCharging && WeaponId == JediWeaponId.RocketLauncher )
			UpdateLock();
	}
}
