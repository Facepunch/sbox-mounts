namespace WorldAtWar;

/// <summary>The arms and gun that the holder sees, playing the game's animations and the sounds in them.</summary>
[Hide]
public sealed class GunView : BaseWeaponModel
{
	/// <summary>How far a step moves the gun, by the holder's speed.</summary>
	const float BobAmount = 0.0035f, ProneRate = 8;
	/// <summary>Inches for one of the game's units of swinging along while running. Chosen by eye.</summary>
	const float SwingAmount = 0.07f;
	const float FlashBrightness = 0.1f;
	static Color WarmLight => new( 1, 0.75f, 0.4f );
	/// <summary>Degrees and radians per second for one of the game's units of idle sway. Chosen by eye.</summary>
	const float IdleAmount = 0.03f, IdleSpeed = 0.45f;
	const float CrouchedSway = 0.6f;
	/// <summary>How fast the gun goes to and from the way it's carried while running.</summary>
	const float RunSpeed = 7;
	const float SwayAmount = 0.12f, MostSway = 1.6f;

	Held _gun;
	GunKind _kind;
	bool _ready;
	GunAction _action;
	GunClip _clip;
	TimeSince _started;
	float _time { get => _started; set => _started = value; }
	int _nextCue;
	float _prone, _crawl;
	float _stride, _bob, _run, _breath, _calm = 1;
	Vector2 _sway;
	Angles _lastLook;

	internal void Start( Held gun, GunKind kind, bool first )
	{
		(_gun, _kind) = (gun, kind);
		MuzzleGameObject = new GameObject( GameObject, true, "Muzzle" );
		ShellEjectGameObject = new GameObject( GameObject, true, "Brass" );
		GunHit.Prepare( kind );
		// Bullets have the streaks of the game
		TracerEffect = null;
		_ = Load();
		if ( first && Play( GunAction.FirstRaise ) ) IsLit = false;
		else
			if ( !Play( GunAction.Raise ) ) Rest();
		Mount?.Sounds?.PlayFlat( kind.Weapon.RaiseSound );
	}

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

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
		if ( !_kind.Clips.TryGetValue( action, out var clip ) ) return false;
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

	bool IsSprinting => SprintMove.Of( _gun.Owner ) is { } move ? move.IsSprinting && _gun.Owner.IsOnGround && _action is not (GunAction.Fire or GunAction.LastShot or GunAction.Pull) : _gun.Owner is { IsValid: true, IsOnGround: true } owner && !_gun.IsAimed && !_gun.IsReloading && _action is not (GunAction.Fire or GunAction.LastShot or GunAction.Pull) && owner.Velocity.WithZ( 0 ).Length > owner.WalkSpeed * 1.15f;
	bool IsEmpty => _gun.HasClip && _gun.Clip1 == 0;

	/// <summary>Show that it's running.</summary>
	internal void Run() => Play( GunAction.Fire );

	/// <summary>Do something that the weapon times by itself.</summary>
	internal void Act( GunAction action ) => Play( action );

	/// <summary>Come back up after something else was in the hands.</summary>
	internal void Return()
	{
		if ( !Play( GunAction.Raise ) ) Rest();
	}

	/// <summary>Where a bone was last drawn.</summary>
	internal Transform? PlaceOf( string bone ) => _ready && Renderer.IsValid() && Renderer.TryGetBoneTransform( bone, out var place ) ? place.WithScale( 1 ) : null;

	void Rest()
	{
		if ( !IsEmpty || !Play( GunAction.EmptyIdle ) ) Play( GunAction.Idle );
	}

	protected override void OnUpdate()
	{
		if ( _clip is null || !_gun.IsValid() ) return;
		if ( _clip.Loops && _clip.Length > 0 && _time >= _clip.Length )
		{
			PlayCues( _clip.Length );
			_time = _time % _clip.Length;
			_nextCue = 0;
		}
		PlayCues( _time );
		Glow();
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
			case GunAction.Idle when IsEmpty && _kind.Clips.ContainsKey( GunAction.EmptyIdle ):
			case GunAction.EmptyIdle when !IsEmpty:
				Rest();
				break;
			// Showing it off ends out of sight
			case GunAction.FirstRaise when done && _kind.IsBlade:
				Play( GunAction.Raise );
				break;
			// Those who throw say when to go on
			case GunAction.Pull or GunAction.Fire or GunAction.LastShot when _kind.Gear != Gear.None:
				break;
			case GunAction.Fire when _gun.IsRunning:
				if ( done ) Play( GunAction.Fire );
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
			var sound = _clip.Cues[_nextCue++].Sound;
			if ( sound == SwitchOff ) IsLit = false;
			else if ( sound == SwitchOn ) IsLit = true;
			Mount?.Sounds?.PlayFlat( sound );
		}
	}

	const string SwitchOff = "tesla_switch_flip_off", SwitchOn = "tesla_switch_flip_on";
	/// <summary>Whether the Wunderwaffe's switch is on.</summary>
	internal bool IsLit { get; private set; } = true;
	TimeUntil _nextGlow;

	/// <summary>The Wunderwaffe's tubes, of which fewer shine as it runs out.</summary>
	void Glow()
	{
		if ( _kind.Special != Special.Tesla || !_ready || !_nextGlow ) return;
		if ( _action == GunAction.Idle ) IsLit = true;
		_nextGlow = 0.1f;
		if ( !IsLit || _gun.Clip1 <= 0 ) return;
		int left = _kind.Upgraded ? (_gun.Clip1 + 1) / 2 : _gun.Clip1;
		var tubes = left switch { 1 => "3", 2 => "2", _ => "" };
		EffectSystem.PlayOn( Scene, $"maps/zombie/fx_zombie_tesla_tube_view{tubes}{(_kind.Upgraded ? "_ug" : "")}", () => PlaceOf( ShellEjectGameObject ) );
	}

	public override void OnDeploy() { }

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		bool last = IsEmpty;
		if ( !(_gun.IsAimed && (last ? PlayAny( GunAction.AimedLastShot, GunAction.AimedFire ) : Play( GunAction.AimedFire ))) )
		{
			if ( last ) PlayAny( GunAction.LastShot, GunAction.Fire );
			else Play( GunAction.Fire );
		}

		if ( !_kind.Weapon.BoltAction && !_kind.Launches && _kind.EjectsBrass ) Eject();
		if ( _gun.InScope || EffectSystem.PlayOn( Scene, _kind.Weapon.ViewFlash, () => PlaceOf( MuzzleGameObject ), GunHit.FlashTime( _kind ) ) is not null ) return;
		DoMuzzleEffect();
		var color = GunHit.FlashColor( _kind );
		foreach ( var effect in MuzzleGameObject.GetComponentsInChildren<ParticleEffect>( true ) )
		{
			effect.LocalSpace = 1;
			if ( color is { } tint ) effect.Tint = tint;
		}
		// By itself this light is far too strong for a gun that's right next to it
		foreach ( var light in MuzzleGameObject.GetComponentsInChildren<ParticleLightRenderer>( true ) )
		{
			light.UseParticleColor = false;
			light.LightColor = (color ?? WarmLight) * MapColors.LightShare;
			light.Brightness = FlashBrightness;
		}
	}

	void Eject()
	{
		if ( PlaceOf( ShellEjectGameObject ) is not { } place || EffectSystem.Play( Scene, _kind.Weapon.ViewBrass, place ) is null ) DoEjectBrass();
	}

	static Transform? PlaceOf( GameObject thing ) => thing.IsValid() ? thing.WorldTransform.WithScale( 1 ) : null;

	public override void OnDryFire() { }

	public override void OnReloadStart()
	{
		if ( _kind.Weapon.Segmented ) PlayAny( GunAction.ReloadStart, GunAction.Reload );
		else if ( IsEmpty ) PlayAny( GunAction.ReloadEmpty, GunAction.Reload );
		else Play( GunAction.Reload );
	}

	public override void OnIncrementalReload() => Play( GunAction.Reload );

	public override void OnReloadFinish()
	{
		if ( _kind.Weapon.Segmented && _action is GunAction.ReloadStart or GunAction.Reload && !Play( GunAction.ReloadEnd ) ) Rest();
	}

	public override void OnReloadCancel()
	{
		if ( _action is GunAction.ReloadStart or GunAction.Reload or GunAction.ReloadEmpty ) Rest();
	}

	/// <summary>Hold the gun in front of the eye, or bring its sights there.</summary>
	internal void Place( CameraComponent camera, in CameraView view )
	{
		if ( Renderer.IsValid() && _ready )
		{
			Follow( MuzzleGameObject, "tag_flash" );
			Follow( ShellEjectGameObject, "tag_brass" );
			Renderer.Enabled = !_gun.InScope && !_gun.IsKnifing && !HandsView.IsBusy( _gun.Owner ) && !ZombiesMode.IsTraveling( _gun.Owner );
		}
		WorldTransform = Frame( camera, view, MathX.Lerp( Gun.GameFov, _kind.Weapon.AimFov, _gun.Aim ) ).ToWorld( Move( view ).ToWorld( AimOffset( _gun.Aim ) ) );
		WorldPosition += view.Rotation.Up * _kind.Lift;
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
		_calm = MathX.Lerp( _calm, SprintMove.Of( _gun.Owner ) is { } low ? low.Stance switch { Stance.Crouched => _kind.Weapon.CrouchCalm, Stance.Prone => _kind.Weapon.ProneCalm, _ => 1 } : _gun.Owner is { IsValid: true, IsDucking: true } ? CrouchedSway : 1, MathF.Min( 1, Time.Delta * 4 ) );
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

		var owner = _gun.Owner;
		float speed = owner.IsValid() && owner.IsOnGround ? MathF.Min( owner.Velocity.WithZ( 0 ).Length, 320 ) : 0;
		_bob = MathX.Lerp( _bob, speed, MathF.Min( 1, Time.Delta * 8 ) );
		_stride = SprintMove.Of( owner ) is { } steps ? steps.Stride : (_stride + _bob * Time.Delta / SprintMove.StrideLength) % 1;
		_run = MathX.Lerp( _run, IsSprinting ? 1 : 0, MathF.Min( 1, Time.Delta * RunSpeed ) );
		float bob = _bob * BobAmount * steady * (1 - _run);
		var idle = Idle();
		float side = MathF.Sin( _stride * MathF.Tau ), up = MathF.Cos( _stride * MathF.Tau * 2 );
		var (move, turned) = (_kind.Weapon.RunOffset, _kind.Weapon.RunTurn);
		var run = new Transform( new Vector3( move.X, move.Y + side * _kind.Weapon.SprintSwing.Side * SwingAmount, move.Z + up * _kind.Weapon.SprintSwing.Up * SwingAmount ) * _run, new Angles( turned.X * _run, turned.Y * _run, turned.Z * _run ).ToRotation() );
		// Those who crawl need their arms for it
		bool lies = SprintMove.Of( owner ) is { Stance: Stance.Prone };
		_prone = MathX.Lerp( _prone, lies ? 1 : 0, MathF.Min( 1, Time.Delta * ProneRate ) );
		_crawl = MathX.Lerp( _crawl, lies ? speed / SprintMove.Speed : 0, MathF.Min( 1, Time.Delta * _kind.Weapon.CrawlRate ) );
		var (lying, crawling, twisted) = (_kind.Weapon.ProneOffset, _kind.Weapon.CrawlOffset, _kind.Weapon.CrawlTurn);
		float low = _prone * (1 - _gun.Aim), far = _crawl * (1 - _gun.Aim);
		run = new Transform( new Vector3( lying.X * low + crawling.X * far, lying.Y * low + crawling.Y * far, lying.Z * low + crawling.Z * far ), new Angles( twisted.X * far, twisted.Y * far, twisted.Z * far ).ToRotation() ).ToWorld( run );
		return new Transform( new Vector3( 0, side * bob - _sway.x * SwayAmount * steady, up * bob * 0.4f + _sway.y * SwayAmount * steady ),
			new Angles( _sway.y * 0.6f * steady + idle.pitch, -_sway.x * 0.6f * steady + idle.yaw, side * bob * 0.8f + idle.roll ).ToRotation() ).ToWorld( run );
	}
}
