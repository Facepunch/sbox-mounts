namespace IWEngine.CallOfDuty;

/// <summary>What a <see cref="GunView"/> has to know about whoever holds the gun.</summary>
interface IGunUser : IValid
{
	GunKind Kind { get; }
	bool IsEmpty { get; }
	bool IsAimed { get; }
	bool IsReloading { get; }
	bool IsSprinting { get; }
	bool InScope { get; }
	/// <summary>Their hands are busy with a wall.</summary>
	bool HandsFull { get; }
	float Aim { get; }
	/// <summary>How someone stands and how fast they walk.</summary>
	/// <param name="Stride">How far along a step is, if they know.</param>
	(Stance Stance, float Speed, float? Stride) Gait { get; }
}

/// <summary>The gun in front of the eyes in a replay, which does what the killer did with it.</summary>
sealed class ReplayView : IGunUser, IReplayView
{
	GunView _view;
	FigureState _state;
	/// <summary>Until the next round goes in, or until a thrower takes out another grenade.</summary>
	float _round, _throws;
	bool _reloads;
	readonly FireLoop _loop = new();
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	public GunKind Gun { get; private set; }
	public float Aim { get; private set; }
	public bool InScope => Aim > CallOfDuty.Gun.ScopeAt && Gun.Weapon.HasScope;
	public bool IsAimed => _state.Aims;

	bool IValid.IsValid => _view.IsValid();
	GunKind IGunUser.Kind => Gun;
	bool IGunUser.IsEmpty => false;
	bool IGunUser.IsReloading => _reloads;
	bool IGunUser.IsSprinting => false;
	bool IGunUser.HandsFull => PlayerMove.NeedsHands( IWMount.Of( GameMount.Id ), _state.Vault?.Pose );
	(Stance, float, float?) IGunUser.Gait => (_state.Stance, _state.InAir ? 0 : _state.Velocity.WithZ( 0 ).Length, null);

	public static ReplayView Create( Scene scene, GunKind gun, ISoldier who )
	{
		var place = scene.CreateObject( true );
		place.Name = "Replay View";
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		place.Tags.Add( "firstperson", "viewmodel" );
		var renderer = Held.AddViewRenderer( place );
		ViewArms.Add( IWMount.Of( GameMount.Id ), renderer, who?.HandsPath );
		var made = new ReplayView { Gun = gun, _view = place.AddComponent<GunView>() };
		made._view.Renderer = renderer;
		made._view.Start( made, gun );
		return made;
	}

	public void Remove()
	{
		_loop.End();
		if ( _view.IsValid() ) _view.GameObject.Destroy();
	}

	public void Update( in FigureState state )
	{
		_state = state;
		if ( !_view.IsValid() ) return;
		_loop.Tend( Sounds );
		Aim = CallOfDuty.Gun.Raise( Aim, state.Aims, Gun );
		bool reloads = state.Reload > 0;
		if ( reloads != _reloads )
		{
			_reloads = reloads;
			_round = Gun.Weapon.ReloadStartTime;
			if ( reloads ) _view.OnReloadStart();
			else _view.OnReloadFinish();
		}
		if ( _reloads && Gun.Weapon.Segmented && (_round -= Time.Delta) <= 0 )
		{
			_round = MathF.Max( 0.1f, Gun.Weapon.ReloadTime );
			_view.OnIncrementalReload();
		}
		if ( _throws > 0 && (_throws -= Time.Delta) <= 0 ) _view.Return();
	}

	public void Shoot()
	{
		if ( !_view.IsValid() ) return;
		if ( !Gun.IsGrenade )
		{
			_view.OnAttack();
			_loop.Shoot( Sounds, Gun.Weapon, null );
			return;
		}
		_view.Act( GunAction.Fire );
		_throws = MathF.Max( 0.1f, Gun.Weapon.FireTime );
	}

	public void Strike()
	{
		if ( _view.IsValid() ) _view.Act( GunAction.Melee );
	}

	IGunInfo IReplayView.Info => Gun;
	public float Zoom( float usual ) => CallOfDuty.Gun.Zoom( usual, Gun, Aim );
	public bool MakesEffect( string name ) => Gun.Weapon.Shell == name;

	/// <summary>Whether that sound comes from the reload that can be seen, which has it already.</summary>
	public bool MakesSound( string name ) => name is not null && (name == Gun.Weapon["reloadSound"] || name == Gun.Weapon["reloadStartSound"] || name == Gun.Weapon["reloadEmptySound"] || name == Gun.Weapon["reloadEndSound"]);

	public void Place( CameraComponent camera )
	{
		if ( _view.IsValid() ) _view.Place( camera, new CameraView { Position = camera.WorldPosition, Rotation = camera.WorldRotation, FieldOfView = camera.FieldOfView } );
	}
}
