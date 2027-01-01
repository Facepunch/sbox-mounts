namespace IWEngine.ModernWarfare2;

/// <summary>The arms and gun that the holder sees, playing the game's animations and the sounds in them.</summary>
[Hide]
public sealed class GunView : BaseWeaponModel
{
	/// <summary>How far a step moves the gun, by the holder's speed.</summary>
	const float BobAmount = 0.0035f, StrideLength = 150;
	const float FlashBrightness = 0.1f;
	static Color WarmLight => new( 1, 0.75f, 0.4f );
	/// <summary>Degrees and radians per second for one of the game's units of idle sway. Chosen by eye.</summary>
	const float IdleAmount = 0.03f, IdleSpeed = 0.45f;
	/// <summary>How far down a knife comes from, and how fast. The game has no animation for that.</summary>
	const float KnifeDrop = 14, KnifeSpeed = 7;
	/// <summary>Where in its swing a knife is held still, and which share of the way down it stays there.</summary>
	const float KnifeRest = 0.2f, KnifeLow = 0.28f;
	const float SwayAmount = 0.12f, MostSway = 1.6f;
	/// <summary>How far one crawls until both arms had their turn, and how much more it moves the gun sideways than walking does, and up.</summary>
	const float CrawlLength = 44, CrawlSide = 2.9f, CrawlUp = 0.7f;

	IGunUser _gun;
	GunKind _kind;
	bool _ready;
	GunAction _action;
	GunClip _clip;
	float _time;
	int _nextCue;
	float _stride, _bob, _breath, _low, _calm = 1, _lies, _crawl;
	/// <summary>The knife, which only shows while it's used. It goes with the bones of the gun's own model.</summary>
	SkinnedModelRenderer _blade;
	Vector2 _sway;
	Angles _lastLook;

	HeartSensor _sensor;

	/// <summary>The one in the left hand, for guns that are held in pairs. It shows only that arm, and this one only the other.</summary>
	GunView _other;
	bool _left;
	Dictionary<GunAction, GunClip> Clips => _left ? _kind.LeftClips : _kind.Clips;

	void AddOther( bool first )
	{
		var place = new GameObject( GameObject, true, "Left" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		// The game holds some pairs further apart
		place.LocalPosition = new Vector3( 0, _kind.Weapon.PairOffset, 0 );
		var renderer = Held.AddViewRenderer( place );
		GetComponentInChildren<ViewArms>( true )?.Share( renderer );
		_other = place.AddComponent<GunView>();
		(_other.Renderer, _other._left) = (renderer, true);
		_other.Start( _gun, _kind, first );
	}

	internal void Start( IGunUser gun, GunKind kind, bool first = false, bool changes = false )
	{
		(_gun, _kind) = (gun, kind);
		MuzzleGameObject = new GameObject( GameObject, true, "Muzzle" );
		ShellEjectGameObject = new GameObject( GameObject, true, "Brass" );
		GunHit.Prepare( kind );
		// Bullets have the streaks of the game
		TracerEffect = null;
		_ = Load();
		if ( kind.IsPair && !_left ) AddOther( first );
		if ( !(changes ? PlayAny( GunAction.AltRaise, GunAction.Raise ) : first && Play( GunAction.FirstRaise ) || Play( GunAction.Raise )) ) Rest();
		if ( !_left ) Mount?.Sounds?.PlayFlat( changes ? kind.Weapon.AltSound : first ? kind.Weapon.FirstRaiseSound ?? kind.Weapon.RaiseSound : kind.Weapon.RaiseSound );
	}

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>Put on the model with the colours that the gun has.</summary>
	internal async Task Dress()
	{
		if ( _other.IsValid() ) _ = _other.Dress();
		int camo = _gun.Camo;
		var (model, graph) = await _kind.LoadViewAsync( camo, _left );
		if ( !this.IsValid() || !Renderer.IsValid() || !_gun.IsValid() || _gun.Camo != camo || !model.IsValid() || model.IsError ) return;
		Renderer.Model = model;
		_kind.Dress( Renderer, _left );
		Renderer.Enabled = true;
		Renderer.Animation.Graph = graph;
		_ready = true;
		if ( !_left ) _sensor ??= HeartSensor.For( Mount, _kind );
	}

	protected override void OnDestroy()
	{
		_sensor?.Dispose();
		_sensor = null;
		base.OnDestroy();
	}

	async Task Load()
	{
		await Dress();
		if ( !this.IsValid() || !_ready || _left ) return;
		if ( await _kind.LoadBladeAsync() is not { IsValid: true, IsError: false } blade || !this.IsValid() ) return;
		var place = new GameObject( GameObject, true, "Knife" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_blade = place.AddComponent<SkinnedModelRenderer>( false );
		_blade.Model = blade;
		_blade.RenderType = ModelRenderer.ShadowRenderType.Off;
		_blade.RenderOptions.Game = false;
		_blade.RenderOptions.Overlay = true;
		_blade.BoneMergeTarget = Renderer;
	}

	bool Play( GunAction action )
	{
		if ( !Clips.TryGetValue( action, out var clip ) ) return false;
		(_action, _clip) = (action, clip);
		_time = 0;
		_nextCue = 0;
		return true;
	}

	bool PlayAny( params ReadOnlySpan<GunAction> actions )
	{
		foreach ( var action in actions )
			if ( Play( action ) ) return true;
		return false;
	}

	bool IsSprinting => _gun.IsSprinting && !_gun.IsAimed && !_gun.IsReloading;
	bool IsEmpty => _left ? _gun.IsLeftEmpty : _gun.IsEmpty;

	/// <summary>Do something that the weapon times by itself.</summary>
	/// <returns>False when there's nothing to show for it.</returns>
	internal bool Act( GunAction action )
	{
		if ( _other.IsValid() ) _other.Act( action );
		return Play( action );
	}

	/// <summary>Take it in the hands again.</summary>
	internal void Return()
	{
		if ( _other.IsValid() ) _other.Return();
		if ( !Play( GunAction.Raise ) ) Rest();
	}

	/// <summary>Where a bone was last drawn.</summary>
	internal Transform? PlaceOf( string bone ) => _ready && Renderer.IsValid() && Renderer.TryGetBoneTransform( bone, out var place ) ? place.WithScale( 1 ) : null;

	bool _away;

	/// <summary>Put it away while the hands are needed to climb over something.</summary>
	void TendHands()
	{
		if ( _gun.HandsFull == _away ) return;
		_away = !_away;
		if ( !Play( _away ? GunAction.PutAway : GunAction.TakeBack ) && !_away ) Rest();
	}

	void Rest()
	{
		if ( _kind.IsKnife )
		{
			if ( Play( GunAction.Slash ) ) _action = GunAction.Idle;
			_low = 1;
			return;
		}
		if ( !IsEmpty || !Play( GunAction.EmptyIdle ) ) Play( GunAction.Idle );
	}

	protected override void OnUpdate()
	{
		if ( _clip is null || !_gun.IsValid() ) return;
		TendHands();
		if ( _sensor is not null && Scene.Camera.IsValid() ) _sensor.Update( Scene.Camera.WorldTransform, _gun is ReplayView ? [] : Match.Hearts( Scene ) );
		_time += Time.Delta * _gun.HasteOf( _action );
		if ( _kind.IsKnife && _action == GunAction.Idle ) _time = _clip.Length * KnifeRest;
		if ( _clip.Loops && _clip.Length > 0 && _time >= _clip.Length )
		{
			PlayCues( _clip.Length );
			_time = _time % _clip.Length;
			_nextCue = 0;
		}
		if ( _action != GunAction.Idle || !_kind.IsKnife ) PlayCues( _time );
		Continue();
		if ( !_ready || !Renderer.Animation.IsValid ) return;
		var parameters = Renderer.Animation.Parameters;
		parameters.Set( ClipGraph.State, _clip.Name );
		parameters.Set( ClipGraph.TimeOf( _clip.Name ), Math.Clamp( _clip.Length > 0 ? _time / _clip.Length : 0, 0, 1 ) );
	}

	/// <summary>Move on to whatever comes after this animation.</summary>
	void Continue()
	{
		bool done = !_clip.Loops && _time >= _clip.Length;
		if ( _kind.IsKnife && _action == GunAction.Idle ) return;
		switch ( _action )
		{
			case GunAction.PutAway when _away:
				break;
			case GunAction.Idle when IsEmpty && Clips.ContainsKey( GunAction.EmptyIdle ):
			case GunAction.EmptyIdle when !IsEmpty:
				Rest();
				break;
			case GunAction.Idle or GunAction.EmptyIdle when IsSprinting:
				PlayAny( GunAction.SprintIn, GunAction.SprintLoop );
				break;
			case GunAction.SprintIn or GunAction.SprintLoop when !IsSprinting:
				if ( !Play( GunAction.SprintOut ) ) Rest();
				break;
			case GunAction.SprintIn when done:
				if ( !Play( GunAction.SprintLoop ) ) Rest();
				break;
			// Pump guns and bolt action rifles load the next round once they've fired
			// The shot itself can be over a bit sooner
			case GunAction.Fire or GunAction.AimedFire when _kind.Weapon.BoltAction && _time < _kind.Weapon.FireTime:
				break;
			case GunAction.Fire or GunAction.AimedFire when _kind.Weapon.BoltAction:
				if ( _gun.IsAimed ? PlayAny( GunAction.AimedRechamber, GunAction.Rechamber ) : Play( GunAction.Rechamber ) ) Eject();
				else if ( done ) Rest();
				break;
			// Rounds that go in one by one wait for the gun to say so
			case GunAction.ReloadStart or GunAction.Reload when done && _gun.IsReloading:
			// And a grenade without its pin waits for the arm
			case GunAction.Pull when done:
				break;
			default:
				if ( done ) Rest();
				break;
		}
	}

	void PlayCues( float until )
	{
		while ( _nextCue < _clip.Cues.Length && until >= _clip.Cues[_nextCue].Time )
		{
			Mount?.Sounds?.PlayFlat( _clip.Cues[_nextCue++].Sound );
		}
	}

	public override void OnDeploy() { }

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( _other.IsValid() && _gun.ShootsLeft )
		{
			_other.OnAttack( hitPoint, origin );
			return;
		}
		bool last = IsEmpty;
		if ( !(_gun.IsAimed && (last ? PlayAny( GunAction.AimedLastShot, GunAction.AimedFire ) : Play( GunAction.AimedFire ))) )
		{
			if ( last ) PlayAny( GunAction.LastShot, GunAction.Fire );
			else Play( GunAction.Fire );
		}

		if ( !_kind.Weapon.BoltAction && !_kind.Launches && _kind.EjectsBrass ) Eject();
		if ( _gun.InScope || _kind.Weapon.Silenced || Effects.PlayOn( Scene, _kind.Weapon.ViewFlash, () => PlaceOf( MuzzleGameObject ) ) is not null ) return;
		DoMuzzleEffect();
		foreach ( var effect in MuzzleGameObject.GetComponentsInChildren<ParticleEffect>( true ) )
			effect.LocalSpace = 1;
		// By itself this light is far too strong for a gun that's right next to it
		foreach ( var light in MuzzleGameObject.GetComponentsInChildren<ParticleLightRenderer>( true ) )
		{
			light.UseParticleColor = false;
			light.LightColor = WarmLight * MapColors.LightShare;
			light.Brightness = FlashBrightness;
		}
	}

	void Eject()
	{
		if ( _gun is ReplayView ) Replay.AsOwn( DropShell );
		else DropShell();
	}

	void DropShell()
	{
		if ( PlaceOf( ShellEjectGameObject ) is not { } place || Effects.Play( Scene, _kind.Weapon.ViewBrass, place ) is null ) DoEjectBrass();
	}

	static Transform? PlaceOf( GameObject thing ) => thing.IsValid() ? thing.WorldTransform.WithScale( 1 ) : null;

	public override void OnDryFire() { }

	public override void OnReloadStart()
	{
		if ( _other.IsValid() ) _other.OnReloadStart();
		if ( _kind.Weapon.Segmented ) PlayAny( GunAction.ReloadStart, GunAction.Reload );
		else if ( IsEmpty ) PlayAny( GunAction.ReloadEmpty, GunAction.Reload );
		else Play( GunAction.Reload );
	}

	public override void OnIncrementalReload() => Act( GunAction.Reload );

	public override void OnReloadFinish()
	{
		if ( _other.IsValid() ) _other.OnReloadFinish();
		if ( _kind.Weapon.Segmented && _action is GunAction.ReloadStart or GunAction.Reload && !Play( GunAction.ReloadEnd ) ) Rest();
	}

	public override void OnReloadCancel()
	{
		if ( _other.IsValid() ) _other.OnReloadCancel();
		if ( _action is GunAction.ReloadStart or GunAction.Reload or GunAction.ReloadEmpty ) Rest();
	}

	/// <summary>Hold the gun in front of the eye, or bring its sights there.</summary>
	internal void Place( CameraComponent camera, in CameraView view )
	{
		Follow();
		if ( _other.IsValid() ) _other.Follow();
		WorldTransform = Frame( camera, view, MathX.Lerp( Gun.GameFov, _kind.Weapon.AimFov, _gun.Aim ) ).ToWorld( Move( view ).ToWorld( new Transform( -_kind.Frame.Eye ).ToWorld( AimOffset( _gun.Aim ) ) ) );
	}

	/// <summary>Where the muzzle of the one that shoots is.</summary>
	internal GameObject MuzzleOf( bool left ) => left && _other.IsValid() ? _other.MuzzleGameObject : MuzzleGameObject;

	void Follow()
	{
		if ( Renderer.IsValid() && _ready )
		{
			Follow( MuzzleGameObject, "tag_flash" );
			Follow( ShellEjectGameObject, "tag_brass" );
			Renderer.Enabled = !_gun.InScope;
			if ( _blade.IsValid() ) _blade.Enabled = Renderer.Enabled && _action is GunAction.Slash or GunAction.Stab;
		}
	}

	/// <summary>Where the eye is, stretched so that things look as wide as the game would draw them.</summary>
	internal static Transform Frame( CameraComponent camera, in CameraView view, float fov )
	{
		var offset = Vector3.Zero;
		var angles = Angles.Zero;
		var fovOffset = 0f;
		CameraEffectSystem.Get( camera.Scene )?.QueryOffsets( camera, out offset, out angles, out fovOffset );

		return new Transform( view.Position + view.Rotation * offset, view.Rotation * angles, new Vector3( DepthOf( camera, view.FieldOfView + fovOffset, fov ), 1, 1 ) );
	}

	/// <summary>How far to stretch things to draw them as wide as the game would, whatever the player's own field of view is.</summary>
	internal static float DepthOf( CameraComponent camera, float seen, float fov )
	{
		float wanted = Gun.HalfTan( fov ) * 0.75f;
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal && camera.ScreenRect is { Height: > 0 } screen ) wanted *= screen.Width / screen.Height;
		return wanted / Gun.HalfTan( seen );
	}

	/// <summary>Keep something on a bone. The bones still are where the gun was last drawn.</summary>
	void Follow( GameObject thing, string bone )
	{
		if ( Renderer.TryGetBoneTransform( bone, out var place ) ) thing.LocalTransform = WorldTransform.ToLocal( place ).WithScale( 1 );
	}

	Transform AimOffset( float aim )
	{
		var path = _kind.AimPath;
		if ( path.Length == 0 ) return global::Transform.Zero;
		float at = aim * (path.Length - 1);
		int frame = Math.Min( (int)at, path.Length - 1 );
		return global::Transform.Lerp( path[frame], path[Math.Min( frame + 1, path.Length - 1 )], at - frame, true );
	}

	/// <summary>
	/// Breathe. Most guns are held in a still pose, which the game moves by itself. Not while aiming, as the sights
	/// have to stay where the bullets go.
	/// </summary>
	Angles Idle()
	{
		var (amount, speed) = _kind.Weapon.Idle;
		_calm = MathX.Lerp( _calm, _gun.Gait.Stance != Stance.Standing ? _kind.Weapon.CrouchCalm : 1, MathF.Min( 1, Time.Delta * 4 ) );
		_breath += Time.Delta * speed * IdleSpeed;
		float much = amount * IdleAmount * _calm * (1 - _gun.Aim);
		return new( MathF.Sin( _breath ) * much, MathF.Sin( _breath * 0.7f ) * much, MathF.Sin( _breath * 0.5f ) * much );
	}

	/// <summary>Sway behind when turning, and bob along when walking.</summary>
	Transform Move( in CameraView view )
	{
		var look = view.Rotation.Angles();
		var turn = (look - _lastLook).Normal;
		_lastLook = look;
		float steady = 1 - _gun.Aim * 0.85f;
		var goal = new Vector2( Math.Clamp( turn.yaw / MathF.Max( Time.Delta, 0.001f ) * 0.01f, -MostSway, MostSway ), Math.Clamp( turn.pitch / MathF.Max( Time.Delta, 0.001f ) * 0.01f, -MostSway, MostSway ) );
		_sway = Vector2.Lerp( _sway, goal, MathF.Min( 1, Time.Delta * 8 ) );

		float speed = MathF.Min( _gun.Gait.Speed, 320 );
		_bob = MathX.Lerp( _bob, speed, MathF.Min( 1, Time.Delta * 8 ) );
		bool lies = _gun.Gait.Stance == Stance.Prone;
		_stride = (_stride + _bob * Time.Delta / (lies ? CrawlLength : StrideLength)) % 1;
		// Running has animations of its own
		float bob = _action is GunAction.SprintIn or GunAction.SprintLoop ? 0 : _bob * BobAmount * steady;
		_low = _kind.IsKnife ? MathX.Lerp( _low, _action == GunAction.Idle ? KnifeLow : 0, MathF.Min( 1, Time.Delta * KnifeSpeed ) ) : 0;
		var idle = Idle();
		float side = MathF.Sin( _stride * MathF.Tau ), up = MathF.Cos( _stride * MathF.Tau * 2 );
		var moved = new Transform( new Vector3( 0, side * bob * MathX.Lerp( 1, CrawlSide, _lies ) - _sway.x * SwayAmount * steady, up * bob * 0.4f * MathX.Lerp( 1, CrawlUp, _lies ) + _sway.y * SwayAmount * steady - _low * KnifeDrop ),
			new Angles( _sway.y * 0.6f * steady + idle.pitch, -_sway.x * 0.6f * steady + idle.yaw, side * bob * 0.8f + idle.roll ).ToRotation() );
		return Crawl( lies, speed ).ToWorld( moved );
	}

	/// <summary>
	/// The arms go down and lay the gun across while crawling. The game has no animation for it either, but says for
	/// each gun how far it goes at full walking speed, which nobody reaches on their belly.
	/// </summary>
	Transform Crawl( bool lies, float speed )
	{
		var gun = _kind.Weapon;
		_lies = MathX.Lerp( _lies, lies ? 1 - _gun.Aim : 0, MathF.Min( 1, Time.Delta * 8 ) );
		_crawl = MathX.Lerp( _crawl, lies ? Math.Clamp( speed / SoldierMove.Speed, 0, 1 ) * (1 - _gun.Aim) : 0, MathF.Min( 1, Time.Delta * MathF.Min( gun.CrawlRate, 10 ) ) );
		if ( _lies < 0.001f && _crawl < 0.001f ) return global::Transform.Zero;
		var (rest, move, turn) = (gun.ProneOffset, gun.CrawlOffset, gun.CrawlTurn);
		// The game counts to the right
		return new Transform( new Vector3( rest.X, -rest.Y, rest.Z ) * _lies + new Vector3( move.X, -move.Y, move.Z ) * _crawl, new Angles( turn.X * _crawl, turn.Y * _crawl, turn.Z * _crawl ).ToRotation() );
	}
}
