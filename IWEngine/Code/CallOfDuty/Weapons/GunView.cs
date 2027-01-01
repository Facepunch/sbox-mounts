namespace IWEngine.CallOfDuty;

/// <summary>The arms and gun that the holder sees, playing the game's animations and the sounds that go with them.</summary>
[Hide]
public sealed class GunView : BaseWeaponModel
{
	/// <summary>How far a step moves the gun, by the holder's speed.</summary>
	const float BobAmount = 0.0035f, ProneRate = 8, SprintRate = 7;
	/// <summary>Degrees and radians per second for one of the game's units of idle sway. Chosen by eye.</summary>
	const float IdleAmount = 0.03f, IdleSpeed = 0.45f;
	const float SwayAmount = 0.12f, MostSway = 1.6f;

	IGunUser _gun;
	GunKind _kind;
	bool _ready;
	GunAction _action;
	GunClip _clip;
	TimeSince _started;
	float _time { get => _started; set => _started = value; }
	/// <summary>How far down the gun goes while someone climbs, how much it turns, and how fast.</summary>
	float _sprint, _prone, _crouch, _moving, _stride, _bob, _breath, _calm = 1;
	Vector2 _sway;
	Angles _lastLook;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	/// <summary>It can change how it fires, which can make its animations differ too.</summary>
	GunKind Kind => _gun.Kind ?? _kind;

	internal void Start( IGunUser gun, GunKind kind )
	{
		(_gun, _kind) = (gun, kind);
		MuzzleGameObject = new GameObject( GameObject, true, "Muzzle" );
		ShellEjectGameObject = new GameObject( GameObject, true, "Brass" );
		GunHit.Prepare( kind );
		// Bullets have the streaks of the game
		TracerEffect = null;
		_ = Load();
		if ( !Play( GunAction.Raise ) ) Rest();
		Mount?.Sounds?.PlayFlat( kind.Weapon["raiseSound"] );
	}

	async Task Load()
	{
		var (model, graph) = await _kind.LoadViewAsync();
		if ( !this.IsValid() || !Renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		Renderer.Model = model;
		Renderer.Enabled = true;
		Renderer.Animation.Graph = graph;
		_ready = true;
	}

	bool Play( GunAction action )
	{
		// Only what its own graph has can be shown
		if ( !Kind.Clips.TryGetValue( action, out var clip ) || !_kind.Clips.Values.Any( x => x.Name == clip.Name ) && !_kind.Clips.TryGetValue( action, out clip ) ) return false;
		(_action, _clip) = (action, clip);
		_time = 0;
		return true;
	}

	bool PlayAny( params ReadOnlySpan<GunAction> actions )
	{
		foreach ( var action in actions )
			if ( Play( action ) ) return true;
		return false;
	}

	bool IsEmpty => _gun.IsEmpty;

	/// <summary>Do something that the weapon times by itself.</summary>
	internal void Act( GunAction action ) => Play( action );

	/// <summary>Come back up after something else was in the hands.</summary>
	internal void Return()
	{
		if ( !Play( GunAction.Raise ) ) Rest();
	}

	/// <summary>Whether it's set up in front of the holder.</summary>
	bool _deployed;

	/// <summary>Set it up, or take it back in the hands.</summary>
	void TendDeploy()
	{
		if ( !_kind.Deploys || _gun.IsAimed == _deployed ) return;
		_deployed = !_deployed;
		if ( _gun.IsReloading || _action is GunAction.Melee && _time < _clip.Length ) return;
		if ( Play( _deployed ? GunAction.Deploy : GunAction.Breakdown ) ) Mount?.Sounds?.PlayFlat( _kind.Weapon[_deployed ? "deploySound" : "breakdownSound"] );
	}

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
		if ( _deployed && Play( GunAction.Deployed ) ) return;
		if ( !IsEmpty || !Play( GunAction.EmptyIdle ) ) Play( GunAction.Idle );
	}

	protected override void OnUpdate()
	{
		if ( _clip is null || !_gun.IsValid() ) return;
		TendHands();
		TendDeploy();
		if ( _clip.Loops && _clip.Length > 0 && _time >= _clip.Length ) _time = _time % _clip.Length;
		Continue();
		if ( !_ready || !Renderer.Animation.IsValid ) return;
		var parameters = Renderer.Animation.Parameters;
		parameters.Set( ClipGraph.State, _clip.Name );
		parameters.Set( ClipGraph.TimeOf( _clip.Name ), Math.Clamp( _clip.At( _time ), 0, 1 ) );
	}

	/// <summary>Move on to whatever comes after this animation.</summary>
	void Continue()
	{
		bool done = !_clip.Loops && _time >= _clip.Length;
		switch ( _action )
		{
			case GunAction.PutAway when _away:
				break;
			case GunAction.Idle when IsEmpty && _kind.Clips.ContainsKey( GunAction.EmptyIdle ):
			case GunAction.EmptyIdle when !IsEmpty:
				Rest();
				break;
			// Those who throw say when to go on
			case GunAction.Pull or GunAction.Fire or GunAction.LastShot when _kind.IsGrenade:
				break;
			// Rifles with a bolt load the next round once they've fired
			// The shot itself can be over a bit sooner
			case GunAction.Fire or GunAction.AimedFire when _kind.Weapon.BoltAction && _time < _kind.Weapon.FireTime:
				break;
			case GunAction.Fire or GunAction.AimedFire when _kind.Weapon.BoltAction:
				if ( _gun.IsAimed ? PlayAny( GunAction.AimedRechamber, GunAction.Rechamber ) : Play( GunAction.Rechamber ) )
				{
					Eject();
					Mount?.Sounds?.PlayFlat( _kind.Weapon["rechamberSound"] );
				}
				else if ( done ) Rest();
				break;
			// Their shot can take longer than its animation, and the bolt only comes after it
			case GunAction.Fire or GunAction.AimedFire when _kind.Weapon.BoltAction:
				break;
			// Rounds that go in one by one wait for the gun to say so
			case GunAction.ReloadStart or GunAction.Reload when done && _gun.IsReloading:
				break;
			default:
				if ( done ) Rest();
				break;
		}
	}

	public override void OnDeploy() { }

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		bool last = IsEmpty;
		// Those that shoot without a pause shake on for as long
		bool goesOn = _kind.Weapon.LoopSound is not null && _action is GunAction.AimedFire or GunAction.Fire && _time < _clip.Length;
		if ( !goesOn && !(_gun.IsAimed && (last ? PlayAny( GunAction.AimedLastShot, GunAction.AimedFire ) : Play( GunAction.AimedFire ))) )
		{
			if ( last ) PlayAny( GunAction.LastShot, GunAction.Fire );
			else Play( GunAction.Fire );
		}
		if ( _kind.Weapon.IsFlamethrower || _kind.Weapon.IsSpotter ) return;
		if ( !_kind.Weapon.BoltAction && !_kind.Launches ) Eject();
		if ( !_gun.InScope ) Effects.PlayOn( Scene, _kind.Weapon.ViewFlash, () => PlaceOf( MuzzleGameObject ) );
	}

	void Eject()
	{
		if ( PlaceOf( ShellEjectGameObject ) is not { } place ) return;
		if ( _gun is ReplayView ) Replay.AsOwn( () => Effects.Play( Scene, _kind.Weapon.Shell, place ) );
		else Effects.Play( Scene, _kind.Weapon.Shell, place );
	}

	static Transform? PlaceOf( GameObject thing ) => thing.IsValid() ? thing.WorldTransform.WithScale( 1 ) : null;

	public override void OnDryFire() { }

	public override void OnReloadStart()
	{
		var sound = _kind.Weapon["reloadSound"];
		if ( _kind.Weapon.Segmented )
		{
			PlayAny( GunAction.ReloadStart, GunAction.Reload );
			sound = _kind.Weapon["reloadStartSound"] ?? sound;
		}
		else if ( IsEmpty )
		{
			PlayAny( GunAction.ReloadEmpty, GunAction.Reload );
			sound = _kind.Weapon["reloadEmptySound"] ?? sound;
		}
		else Play( GunAction.Reload );
		_reload = Mount?.Sounds?.PlayFlat( sound );
	}

	/// <summary>One recording of the whole reload, which has to end when that does.</summary>
	SoundHandle _reload;

	public override void OnIncrementalReload()
	{
		Play( GunAction.Reload );
		Mount?.Sounds?.PlayFlat( _kind.Weapon["reloadSound"] );
	}

	public override void OnReloadFinish()
	{
		if ( !_kind.Weapon.Segmented || _action is not (GunAction.ReloadStart or GunAction.Reload) ) return;
		if ( Play( GunAction.ReloadEnd ) ) Mount?.Sounds?.PlayFlat( _kind.Weapon["reloadEndSound"] );
		else Rest();
	}

	public override void OnReloadCancel()
	{
		_reload?.Stop( 0.1f );
		if ( _action is GunAction.ReloadStart or GunAction.Reload or GunAction.ReloadEmpty ) Rest();
	}

	protected override void OnDestroy()
	{
		_reload?.Stop( 0.1f );
		base.OnDestroy();
	}

	/// <summary>Hold the gun in front of the eye, or bring its sights there.</summary>
	internal void Place( CameraComponent camera, in CameraView view )
	{
		if ( Renderer.IsValid() && _ready )
		{
			Follow( MuzzleGameObject, "tag_flash" );
			Follow( ShellEjectGameObject, "tag_brass" );
			Renderer.Enabled = !_gun.InScope;
		}
		WorldTransform = Frame( camera, view, MathX.Lerp( Held.GameFov, _kind.Weapon.AimGunFov, _kind.Weapon.IsSpotter ? 0 : _gun.Aim ) ).ToWorld( new Transform( _kind.SightNudge * _gun.Aim ) ).ToWorld( Move( view ).ToWorld( AimOffset( _gun.Aim ) ) );
	}

	/// <summary>Where the eye is, stretched so that things look as wide as the game would draw them.</summary>
	static Transform Frame( CameraComponent camera, in CameraView view, float fov )
	{
		var offset = Vector3.Zero;
		var angles = Angles.Zero;
		var fovOffset = 0f;
		CameraEffectSystem.Get( camera.Scene )?.QueryOffsets( camera, out offset, out angles, out fovOffset );
		return new Transform( view.Position + view.Rotation * offset, view.Rotation * angles, new Vector3( DepthOf( camera, view.FieldOfView + fovOffset, fov ), 1, 1 ) );
	}

	/// <summary>How far to stretch things to draw them as wide as the game would, whatever the player's own field of view is.</summary>
	static float DepthOf( CameraComponent camera, float seen, float fov )
	{
		float wanted = Held.HalfTan( fov ) * 0.75f;
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal && camera.ScreenRect is { Height: > 0 } screen ) wanted *= screen.Width / screen.Height;
		return wanted / Held.HalfTan( seen );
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
		return _kind.Halfway( global::Transform.Lerp( path[frame], path[Math.Min( frame + 1, path.Length - 1 )], at - frame, true ), _clip.Name, Math.Clamp( _clip.At( _time ), 0, 1 ) );
	}

	/// <summary>
	/// Breathe. Most guns are held in a still pose, which the game moves by itself. Not while aiming, as the sights
	/// have to stay where the bullets go.
	/// </summary>
	Angles Idle( Stance stance )
	{
		var gun = _kind.Weapon;
		_calm = MathX.Lerp( _calm, stance switch { Stance.Crouched => gun.Number( "idleCrouchFactor", 0.75f ), Stance.Prone => gun.Number( "idleProneFactor", 0.25f ), _ => 1 }, MathF.Min( 1, Time.Delta * 4 ) );
		_breath += Time.Delta * IdleSpeed;
		float much = gun.Number( "hipIdleAmount", 30 ) * IdleAmount * _calm * (1 - _gun.Aim);
		return new( MathF.Sin( _breath ) * much, MathF.Sin( _breath * 0.7f ) * much, MathF.Sin( _breath * 0.5f ) * much );
	}

	/// <summary>Sway behind when turning, and bob along when walking.</summary>
	Transform Move( in CameraView view )
	{
		var look = view.Rotation.Angles();
		var turn = (look - _lastLook).Normal;
		_lastLook = look;
		float steady = 1 - _gun.Aim * 0.85f, free = 1 - _gun.Aim, delta = MathF.Max( Time.Delta, 0.001f );
		var goal = new Vector2( Math.Clamp( turn.yaw / delta * 0.01f, -MostSway, MostSway ), Math.Clamp( turn.pitch / delta * 0.01f, -MostSway, MostSway ) );
		_sway = Vector2.Lerp( _sway, goal, MathF.Min( 1, Time.Delta * 8 ) );

		var (stance, speed, stride) = _gun.Gait;
		speed = MathF.Min( speed, 320 );
		_bob = MathX.Lerp( _bob, speed, MathF.Min( 1, Time.Delta * 8 ) );
		_stride = stride ?? (_stride + _bob * Time.Delta / SoldierMove.StrideLength) % 1;
		float bob = _bob * BobAmount * steady;
		var idle = Idle( stance );
		float side = MathF.Sin( _stride * MathF.Tau ), up = MathF.Cos( _stride * MathF.Tau * 2 );

		// How it's held away while someone moves, crouches or crawls
		var gun = _kind.Weapon;
		_prone = MathX.Lerp( _prone, stance == Stance.Prone ? 1 : 0, MathF.Min( 1, Time.Delta * ProneRate ) );
		_crouch = MathX.Lerp( _crouch, stance == Stance.Crouched ? 1 : 0, MathF.Min( 1, Time.Delta * ProneRate ) );
		var name = stance switch { Stance.Prone => "prone", Stance.Crouched => "ducked", _ => "stand" };
		float least = stance == Stance.Prone ? 0 : gun.Number( $"{name}MoveMinSpeed" );
		float goes = Math.Clamp( (speed - least) / MathF.Max( 1, SoldierMove.Speed - least ), 0, 1 );
		_moving = MathX.Lerp( _moving, goes, MathF.Min( 1, Time.Delta * gun.Number( stance == Stance.Prone ? "posProneMoveRate" : "posMoveRate", 5 ) ) );
		Vector3 held( string stance, string what ) => gun.Offset( stance, what ) is var x ? new( x.X, -x.Y, x.Z ) : default;
		var offset = (held( "prone", "Ofs" ) * _prone + held( "ducked", "Ofs" ) * _crouch + held( name, "Move" ) * _moving) * free;
		_sprint = MathX.Lerp( _sprint, _gun.IsSprinting ? 1 : 0, MathF.Min( 1, Time.Delta * SprintRate ) );
		offset += held( "sprint", "Move" ) * (_sprint * free);
		Angles turned( string stance ) => new( gun.Number( $"{stance}RotP" ), gun.Number( $"{stance}RotY" ), gun.Number( $"{stance}RotR" ) );
		var twist = turned( name ) * (_moving * free) + turned( "sprint" ) * (_sprint * free);
		return new Transform( new Vector3( 0, side * bob - _sway.x * SwayAmount * steady, up * bob * 0.4f + _sway.y * SwayAmount * steady ),
			new Angles( _sway.y * 0.6f * steady + idle.pitch, -_sway.x * 0.6f * steady + idle.yaw, side * bob * 0.8f + idle.roll ).ToRotation() ).ToWorld( new Transform( offset, twist.ToRotation() ) );
	}
}
