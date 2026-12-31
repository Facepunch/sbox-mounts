namespace IWEngine.WorldAtWar;

/// <summary>Anything from the game that players hold: guns, knives, grenades and mines. How it lies around, and how its holder and others see it.</summary>
public abstract partial class Held : BaseCombatWeapon, IHeldGun
{
	/// <summary>The view the game's guns are made for, across a 4:3 screen.</summary>
	internal const float GameFov = 65;

	/// <summary>The game's name for it.</summary>
	[Property] public string GunName { get; set; }
	/// <summary>How it lies around while nobody has it.</summary>
	[Property] public SkinnedModelRenderer Loose { get; set; }

	private protected static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	private protected static SoundLibrary Sounds => Mount?.Sounds;
	internal GunKind Kind => Mount?.GetGun( GunName );
	/// <summary>What its holder sees while it isn't used.</summary>
	private protected virtual GunKind ViewKind => Kind;

	internal virtual bool IsAimed => false;
	/// <summary>How far the sights are up, from 0 to 1.</summary>
	internal virtual float Aim => 0;
	internal virtual bool InScope => false;
	internal virtual bool IsRunning => false;
	internal virtual bool HasClip => false;

	IGunInfo IHeldGun.Info => Kind;
	bool IHeldGun.IsAimed => this is Gun { IsAiming: true };

	private protected bool IsLocal => Owner.IsValid() && !IsProxy;
	private protected bool IsFirstPerson => IsLocal && !Owner.ThirdPerson;
	private protected GunView View => ViewModel.IsValid() ? ViewModel.GetComponent<GunView>() : null;

	/// <summary>The holder has raised it before, so there is no need to show it off again.</summary>
	bool _raised;

	/// <summary>Bring it up again after the hands were busy with something else.</summary>
	internal void TakeUp() => View?.Return();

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
		_ = Show( Loose, kind );
	}

	/// <summary>Give a renderer the outside of something, without holding up the game.</summary>
	static async Task Show( SkinnedModelRenderer renderer, GunKind kind )
	{
		var model = await kind.LoadWorldAsync();
		if ( !renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		renderer.Model = model;
		renderer.Enabled = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Loose.IsValid() ) Loose.GameObject.Enabled = !IsHeld;
		TendKnife();
	}

	protected override void OnControl()
	{
		base.OnControl();
		ReadKnifeKey();
	}

	protected override void OnHolstered()
	{
		PutKnifeAway();
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || !IsLocal || ViewKind is not { } kind ) return;
		var view = new GameObject( GameObject, true, "View" );
		view.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		view.Tags.Add( "firstperson", "viewmodel" );
		var renderer = view.AddComponent<SkinnedModelRenderer>( false );
		renderer.UseAnimGraph = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		ViewArms.Add( Mount, renderer, Owner );
		var model = view.AddComponent<GunView>();
		model.Renderer = renderer;
		ViewModel = view;
		model.Start( this, kind, !_raised );
		DeployTime = _raised || !kind.Clips.ContainsKey( GunAction.FirstRaise ) ? kind.Weapon.RaiseTime : kind.Weapon.FirstRaiseTime;
		SetNextPrimaryFire( DeployTime );
		_raised = true;
		// Or the first stab wouldn't show
		_ = Blade?.LoadViewAsync();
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
		_ = Show( model.Renderer, kind );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		View?.Place( camera, view );
		if ( IsKnifing ) _knife.Place( camera, view );
	}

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
		PutKnifeAway();
		DestroyViewModel();
		DestroyWorldModel();
		base.OnDestroy();
	}
}
