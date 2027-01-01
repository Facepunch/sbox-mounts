namespace IWEngine.ModernWarfare2;

/// <summary>A gun or knife from the game. How it lies around, and how its holder and others see it.</summary>
public abstract partial class Held : BaseCombatWeapon, IGunUser, IHeldGun
{
	/// <summary>The view the game's guns are made for, across a 4:3 screen.</summary>
	internal const float GameFov = 65;

	/// <summary>The game's name for it.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	/// <summary>How it lies around while nobody has it.</summary>
	[Property] public SkinnedModelRenderer Loose { get; set; }

	private protected static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	private protected static SoundLibrary Sounds => Mount?.Sounds;
	internal virtual GunKind Kind => Mount?.GetGun( GunName );

	internal virtual bool IsAimed => false;
	/// <summary>How far the sights are up, from 0 to 1.</summary>
	internal virtual float Aim => 0;
	internal virtual bool InScope => false;
	internal virtual bool HasClip => false;

	GunKind IGunUser.Kind => Kind;
	IGunInfo IHeldGun.Info => Kind;
	bool IHeldGun.IsAimed => IsAimed;
	bool IGunUser.IsEmpty => HasClip && Clip1 == 0;
	bool IGunUser.IsLeftEmpty => HasClip && Clip2 == 0;
	bool IGunUser.ShootsLeft => ShootsLeft;
	internal virtual bool ShootsLeft => false;
	internal virtual float HasteOf( GunAction action ) => 1;
	float IGunUser.HasteOf( GunAction action ) => HasteOf( action );
	bool IGunUser.IsAimed => IsAimed;
	bool IGunUser.IsReloading => IsReloading;
	bool IGunUser.InScope => InScope;
	float IGunUser.Aim => Aim;
	/// <summary>Busy with a wall, or only just taking it back.</summary>
	private protected bool HandsFull => PlayerMove.HandsFree( Owner ) is var free && (free <= 0 || free < (Kind?.Weapon.QuickRaiseTime ?? 0));
	bool IGunUser.HandsFull => PlayerMove.HandsFree( Owner ) <= 0;
	bool IGunUser.IsSprinting => Owner is { IsValid: true, IsOnGround: true } owner && (SoldierMove.Of( owner )?.IsSprinting ?? owner.Velocity.WithZ( 0 ).Length > owner.WalkSpeed * 1.15f);
	(Stance, float) IGunUser.Gait => Owner is { IsValid: true } owner ? (SoldierMove.Of( owner )?.Stance ?? (owner.IsDucking ? Stance.Crouched : Stance.Standing), owner.IsOnGround ? owner.Velocity.WithZ( 0 ).Length : 0) : default;

	private protected bool IsLocal => Owner.IsValid() && !IsProxy;
	private protected bool IsFirstPerson => IsLocal && !Owner.ThirdPerson;
	private protected GunView View => ViewModel.IsValid() ? ViewModel.GetComponent<GunView>() : null;

	/// <summary>The colours of it, see <see cref="ModernWarfare2.Camo"/>.</summary>
	[Sync( SyncFlags.FromHost )] public int Camo { get; set; }
	int IGunUser.Camo => Camo;
	private protected int _shownCamo;

	/// <summary>The holder has raised it before, so there is no need to show it off again.</summary>
	bool _raised;

	/// <summary>Set up a new prefab.</summary>
	internal abstract void Configure( GunKind kind );

	protected override async Task OnLoad()
	{
		await base.OnLoad();
		// Players who join have to mount the game themselves
		await GameMount.ReadyAsync();
		if ( !this.IsValid() || Kind is not { } kind ) return;
		if ( UsesAmmo ) PrimaryAmmoType ??= GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		DisplayIcon ??= kind.Weapon.Icon is null ? null : Texture.Load( kind.IconPath );
		_ = Show( Loose, kind, Camo );
	}

	/// <summary>Give a renderer the outside of something, without holding up the game.</summary>
	static async Task Show( SkinnedModelRenderer renderer, GunKind kind, int camo )
	{
		var model = await kind.LoadWorldAsync( camo );
		if ( !renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		renderer.Model = model;
		kind.Dress( renderer );
		renderer.Enabled = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Loose.IsValid() ) Loose.GameObject.Enabled = !IsHeld;
		if ( _shownCamo != Camo && Kind is { } kind )
		{
			_shownCamo = Camo;
			if ( Loose.IsValid() ) _ = Show( Loose, kind, Camo );
			if ( WorldModel.IsValid() && WorldModel.GetComponent<SkinnedModelRenderer>( true ) is { } outside ) _ = Show( outside, kind, Camo );
			if ( WorldModel.IsValid() && WorldModel.GetComponent<GunBody>()?.Left is { } other ) _ = Show( other, kind, Camo );
			if ( View is { } view ) _ = view.Dress();
		}
		TendKnife();
	}

	/// <summary>Take off everything that shows it, and put it on again as something else.</summary>
	private protected void ShowAnew( GunKind kind )
	{
		if ( Loose.IsValid() ) _ = Show( Loose, kind, Camo );
		if ( WorldModel.IsValid() ) CreateWorldModel();
		if ( !ViewModel.IsValid() ) return;
		DestroyViewModel();
		ShowView( false );
	}

	protected override void OnControl()
	{
		base.OnControl();
		ReadKnifeKey();
	}

	protected override void OnHolstered()
	{
		_knifing = false;
		base.OnHolstered();
	}

	protected override void CreateViewModel() => ShowView( false );

	/// <param name="changes">It only turns into its other half.</param>
	private protected void ShowView( bool changes )
	{
		if ( ViewModel.IsValid() || !IsLocal || Kind is not { } kind ) return;
		var view = new GameObject( GameObject, true, "View" );
		view.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		view.Tags.Add( "firstperson", "viewmodel" );
		var renderer = AddViewRenderer( view );
		ViewArms.Add( Mount, renderer, Owner );
		var model = view.AddComponent<GunView>();
		model.Renderer = renderer;
		ViewModel = view;
		model.Start( this, kind, !_raised, changes );
		DeployTime = changes ? kind.Weapon.AltRaiseTime : _raised || !kind.Clips.ContainsKey( GunAction.FirstRaise ) ? kind.Weapon.RaiseTime : kind.Weapon.FirstRaiseTime;
		SetNextPrimaryFire( DeployTime );
		_raised = true;
	}

	/// <summary>What draws something in front of the eyes. It stays hidden until it has a model.</summary>
	internal static SkinnedModelRenderer AddViewRenderer( GameObject on )
	{
		var renderer = on.AddComponent<SkinnedModelRenderer>( false );
		renderer.UseAnimGraph = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		return renderer;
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
		GunHit.Prepare( kind );
		model.Start( Mount, kind );
		model.Renderer = world.AddComponent<SkinnedModelRenderer>( false );
		WorldModel = world;
		_ = Show( model.Renderer, kind, Camo );
		if ( !kind.IsPair ) return;
		var left = new GameObject( HolderRenderer.GetBoneObject( "hold_L" ) ?? world, true, "Left" );
		left.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		model.Left = left.AddComponent<SkinnedModelRenderer>( false );
		model.LeftMuzzle = new GameObject( left, true, "Muzzle" ) { LocalTransform = kind.WorldMuzzle };
		_ = Show( model.Left, kind, Camo );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view ) => View?.Place( camera, view );

	internal static float HalfTan( float degrees ) => Crosshair.HalfTan( degrees );

	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !player.IsValid() ) return base.OnDrop();

		var eye = player.EyeTransform;
		var velocity = player.Velocity + eye.Forward * 200 + Vector3.Up * 100;
		Network.DropOwnership();
		GameObject.SetParent( null, true );
		GameObject.Enabled = true;
		WorldPosition = eye.Position + eye.Forward * 48;
		Slot = -1;
		if ( GetComponent<Rigidbody>( true ) is { } body )
		{
			body.Velocity = velocity;
			body.AngularVelocity = Vector3.Random * 8;
		}
		return true;
	}

	protected override void OnDestroy()
	{
		DestroyViewModel();
		DestroyWorldModel();
		base.OnDestroy();
	}
}
