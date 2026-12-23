namespace BlackOps2;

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
	const float SwayAmount = 0.12f, MostSway = 1.6f;

	Gun _gun;
	GunKind _kind;
	bool _ready;
	GunAction _action;
	GunClip _clip;
	TimeSince _started;
	/// <summary>How much faster than normal the animation goes.</summary>
	float _rate = 1;
	float _time { get => _started * _rate; set => _started = value / _rate; }
	int _nextCue;
	float _stride, _bob, _breath, _calm = 1;
	Vector2 _sway;
	Angles _lastLook;

	internal void Start( Gun gun, GunKind kind, bool first )
	{
		(_gun, _kind) = (gun, kind);
		MuzzleGameObject = new GameObject( GameObject, true, "Muzzle" );
		ShellEjectGameObject = new GameObject( GameObject, true, "Brass" );
		GunHit.Prepare( kind );
		// Bullets have the streaks of the game
		TracerEffect = null;
		_ = Load();
		if ( !first || !Play( GunAction.FirstRaise ) )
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
		_rate = action is GunAction.ReloadStart or GunAction.Reload or GunAction.ReloadEmpty or GunAction.ReloadEnd ? 1 / _gun.ReloadScale : 1;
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

	bool IsSprinting => _gun.Owner is { IsValid: true, IsOnGround: true } owner && !_gun.IsAiming && !_gun.IsReloading && (_gun.Move is { } move ? move.IsSprinting : owner.Velocity.WithZ( 0 ).Length > owner.WalkSpeed * 1.15f);
	bool IsDiving => _gun.Move is { IsDiving: true } && _kind.Clips.ContainsKey( GunAction.Dive );
	bool IsCrawling => _gun.Move is { Stance: Stance.Prone } && !_gun.IsAiming && !_gun.IsReloading && _gun.Owner.WishVelocity.Length > 1 && _kind.Clips.ContainsKey( CrawlWay );
	/// <summary>The hands crawl along with the player.</summary>
	GunAction CrawlWay
	{
		get
		{
			var way = Rotation.FromYaw( -_gun.Owner.EyeAngles.yaw ) * _gun.Owner.WishVelocity;
			return MathF.Abs( way.x ) >= MathF.Abs( way.y ) ? way.x >= 0 ? GunAction.CrawlForward : GunAction.CrawlBack : way.y > 0 ? GunAction.CrawlLeft : GunAction.CrawlRight;
		}
	}
	bool IsEmpty => _gun.HasClip && _gun.Clip1 == 0;

	/// <summary>Show that it's running.</summary>
	internal void Run() => Play( GunAction.Fire );

	void Rest()
	{
		if ( IsDiving && PlayAny( GunAction.DiveIn, GunAction.Dive ) ) return;
		if ( IsCrawling && PlayAny( GunAction.CrawlIn, CrawlWay ) ) return;
		if ( IsSprinting && PlayAny( GunAction.SprintIn, GunAction.Sprint ) ) return;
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
		Continue();
		if ( !_ready || !Renderer.Animation.IsValid ) return;
		var parameters = Renderer.Animation.Parameters;
		parameters.Set( ClipGraph.State, _clip.Name );
		parameters.Set( ClipGraph.TimeOf( _clip.Name ), _clip.Length > 0 ? Math.Clamp( _time / _clip.Length, 0, 1 ) : 0 );
	}

	/// <summary>Move on to whatever comes after this animation.</summary>
	void Continue()
	{
		bool done = !_clip.Loops && _time >= _clip.Length;
		switch ( _action )
		{
			case not (GunAction.DiveIn or GunAction.Dive) when IsDiving:
				Rest();
				break;
			case GunAction.DiveIn or GunAction.Dive when !IsDiving:
				if ( !Play( GunAction.DiveOut ) ) Rest();
				break;
			case GunAction.DiveIn when done:
				Play( GunAction.Dive );
				break;
			case GunAction.CrawlIn or (>= GunAction.CrawlForward and <= GunAction.CrawlLeft) when !IsCrawling:
				if ( !Play( GunAction.CrawlOut ) ) Rest();
				break;
			case GunAction.CrawlIn when done:
			case >= GunAction.CrawlForward and <= GunAction.CrawlLeft when _action != CrawlWay:
				Play( CrawlWay );
				break;
			case GunAction.Idle when IsSprinting || IsCrawling || IsEmpty && _kind.Clips.ContainsKey( GunAction.EmptyIdle ):
			case GunAction.EmptyIdle when IsSprinting || IsCrawling || !IsEmpty:
				Rest();
				break;
			case GunAction.SprintIn or GunAction.Sprint when !IsSprinting:
				if ( !Play( GunAction.SprintOut ) ) Rest();
				break;
			case GunAction.SprintIn when done:
				if ( !Play( GunAction.Sprint ) ) Rest();
				break;
			case GunAction.Fire when _gun.IsRunning:
				if ( done ) Play( GunAction.Fire );
				break;
			// Pump guns and bolt action rifles load the next round once they've fired
			case GunAction.Fire or GunAction.AimedFire when _kind.Weapon.BoltAction && _time >= _kind.Weapon.FireTime:
				if ( _gun.IsAiming ? PlayAny( GunAction.AimedRechamber, GunAction.Rechamber ) : Play( GunAction.Rechamber ) ) Eject();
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
		while ( _nextCue < _clip.Cues.Length && until >= _clip.Cues[_nextCue].Time ) Mount?.Sounds?.PlayFlat( _clip.Cues[_nextCue++].Sound );
	}

	public override void OnDeploy() { }

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		bool last = IsEmpty;
		if ( !(_gun.IsAiming && (last ? PlayAny( GunAction.AimedLastShot, GunAction.AimedFire ) : Play( GunAction.AimedFire ))) )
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
			light.LightColor = color ?? WarmLight;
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
			Renderer.Enabled = !_gun.InScope && !_gun.IsBusy;
		}
		WorldTransform = Frame( camera, view, MathX.Lerp( Gun.GameFov, _kind.Weapon.AimFov, _gun.Aim ) ).ToWorld( Move( view ).ToWorld( AimOffset( _gun.Aim ) ) );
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

	/// <summary>The gun comes back after the knife was used.</summary>
	internal void Return()
	{
		if ( !Play( GunAction.Raise ) ) Rest();
	}

	/// <summary>Keep something on a bone. The bones still are where the gun was last drawn.</summary>
	void Follow( GameObject thing, string bone )
	{
		if ( Renderer.TryGetBoneTransform( bone, out var place ) ) thing.LocalTransform = WorldTransform.ToLocal( place ).WithScale( 1 );
	}

	Transform AimOffset( float aim )
	{
		var path = _kind.AimPath;
		if ( path.Length == 0 || aim <= 0 ) return global::Transform.Zero;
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
		var (amount, speed, crouched, prone) = _kind.Weapon.Idle;
		_calm = MathX.Lerp( _calm, _gun.Move?.Stance switch { Stance.Prone => prone, Stance.Crouched => crouched, _ => 1 }, MathF.Min( 1, Time.Delta * 4 ) );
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
		_stride = (_stride + _bob * Time.Delta / StrideLength) % 1;
		// These animations have steps of their own
		float bob = _action is GunAction.SprintIn or GunAction.Sprint or >= GunAction.DiveIn ? 0 : _bob * BobAmount * steady;
		var idle = Idle();
		float side = MathF.Sin( _stride * MathF.Tau ), up = MathF.Cos( _stride * MathF.Tau * 2 );
		return new( new Vector3( 0, side * bob - _sway.x * SwayAmount * steady, up * bob * 0.4f + _sway.y * SwayAmount * steady ),
			new Angles( _sway.y * 0.6f * steady + idle.pitch, -_sway.x * 0.6f * steady + idle.yaw, side * bob * 0.8f + idle.roll ).ToRotation() );
	}
}
