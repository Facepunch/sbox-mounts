namespace IWEngine.ModernWarfare2;

/// <summary>What a <see cref="GunView"/> has to know about whoever holds the gun.</summary>
interface IGunUser : IValid
{
	GunKind Kind { get; }
	bool IsEmpty { get; }
	/// <summary>The same for the gun in the other hand, and whether that's the one that shoots now.</summary>
	bool IsLeftEmpty => false;
	bool ShootsLeft => false;
	bool IsAimed { get; }
	bool IsReloading { get; }
	bool IsSprinting { get; }
	bool InScope { get; }
	/// <summary>Their hands are busy with a wall.</summary>
	bool HandsFull { get; }
	int Camo { get; }
	float Aim { get; }
	/// <summary>How much faster than usual they do something.</summary>
	float HasteOf( GunAction action );
	/// <summary>How someone stands and how fast they walk.</summary>
	(Stance Stance, float Speed) Gait { get; }
}

/// <summary>The gun in front of the eyes in a replay, which does what the killer did with it.</summary>
sealed class ReplayView : IGunUser, IReplayView
{
	GunView _view;
	FigureState _state;
	/// <summary>Until the next round goes in, or until a thrower takes out another grenade.</summary>
	float _round, _throws;
	bool _reloads;
	int _camo;

	public GunKind Gun { get; private set; }
	public float Aim { get; private set; }
	public bool InScope => Aim > ModernWarfare2.Gun.ScopeAt && Gun.Weapon.Scope is not null;
	public bool IsAimed => _state.Aims;

	bool IValid.IsValid => _view.IsValid();
	GunKind IGunUser.Kind => Gun;
	int IGunUser.Camo => _camo;
	bool IGunUser.IsEmpty => false;
	bool IGunUser.IsReloading => _reloads;
	float IGunUser.HasteOf( GunAction action ) => 1;
	bool IGunUser.IsSprinting => _state.Moves && _state.Sprints;
	bool IGunUser.HandsFull => PlayerMove.NeedsHands( IWMount.Of( GameMount.Id ), _state.Vault?.Pose );
	(Stance, float) IGunUser.Gait => (_state.Stance, _state.InAir ? 0 : _state.Velocity.WithZ( 0 ).Length);

	public static ReplayView Create( Scene scene, GunKind gun, ISoldier who, int camo )
	{
		var place = scene.CreateObject( true );
		place.Name = "Replay View";
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		place.Tags.Add( "firstperson", "viewmodel" );
		var renderer = Held.AddViewRenderer( place );
		ViewArms.Add( IWMount.Of( GameMount.Id ), renderer, who?.HandsPath );
		var made = new ReplayView { Gun = gun, _camo = camo, _view = place.AddComponent<GunView>() };
		made._view.Renderer = renderer;
		made._view.Start( made, gun );
		return made;
	}

	public void Remove()
	{
		if ( _view.IsValid() ) _view.GameObject.Destroy();
	}

	public void Update( in FigureState state )
	{
		_state = state;
		if ( !_view.IsValid() ) return;
		Aim = ModernWarfare2.Gun.Raise( Aim, state.Aims, Gun );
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
			return;
		}
		_view.Act( GunAction.Fire );
		_throws = MathF.Max( 0.1f, Gun.Weapon.FireTime );
	}

	public void Strike()
	{
		if ( _view.IsValid() ) _view.Act( GunAction.Slash );
	}

	IGunInfo IReplayView.Info => Gun;
	public float Zoom( float usual ) => ModernWarfare2.Gun.Zoom( usual, Gun, Aim );
	public bool MakesEffect( string name ) => Gun.Weapon.ViewBrass == name;

	/// <summary>Whether that sound comes from the reload that can be seen, which has it already.</summary>
	public bool MakesSound( string name ) => name is not null && Gun.Weapon is var gun && (name == gun.ReloadSound || name == gun.ReloadStartSound || name == gun.ReloadEmptySound || name == gun.ReloadEndSound);

	public void Place( CameraComponent camera )
	{
		if ( _view.IsValid() ) _view.Place( camera, new CameraView { Position = camera.WorldPosition, Rotation = camera.WorldRotation, FieldOfView = camera.FieldOfView } );
	}
}
