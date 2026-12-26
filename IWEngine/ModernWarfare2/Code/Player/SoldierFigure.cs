using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>What someone does at the moment, as far as it can be seen.</summary>
struct FigureState
{
	public Stance Stance;
	public Vector3 Velocity;
	/// <summary>They want to get somewhere, instead of being pushed.</summary>
	public bool Moves, Aims, InAir, Climbs, Sprints;
	/// <summary>They were hit and fight on from the ground.</summary>
	public bool IsDown;
	/// <summary>Where they look, and where their feet point.</summary>
	public Angles Eyes;
	public float Yaw;
	/// <summary>Seconds that a reload takes, or 0 without one.</summary>
	public float Reload;
	public bool ReloadsByRound;
}

/// <summary>Moves the body of a soldier the way the game does. Players and those who fight by themselves share it.</summary>
sealed class SoldierFigure( SkinnedModelRenderer body )
{
	const float RunJumpSpeed = 120, GestureBlend = 0.12f, ShotLength = 0.3f;
	const string HandBone = "tag_weapon_right", LeftHandBone = "tag_weapon_left";

	public SkinnedModelRenderer Body => body;
	public GunKind Gun { get; private set; }
	Hold? _wantedHold;
	Hold _hold;
	SoldierClips _clips;
	Pose _pose;
	float _whole, _time;
	bool _wasInAir, _moves, _down;
	Stance _stance;

	Gesture _gesture;
	float _gestureTime, _gestureLength, _gestureWeight;
	bool _gesturing;
	TimeSince _sinceShot = 10;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	public bool IsReady => body.IsValid() && _clips is not null && body.Animation.IsValid;
	/// <summary>How far along the run is that is shown, for the sound of the feet.</summary>
	public Pose Pose => _pose;

	public static Hold HoldOf( GunKind gun ) => gun is null || gun.IsKnife ? Hold.Hands : gun.IsShield ? Hold.Shield : gun.IsPair ? Hold.Pair : gun.Id == GunKind.ThrowingKnife ? Hold.Knife : gun.IsGrenade ? Hold.Grenade : gun.Launches && !gun.Lobs ? Hold.Launcher : gun.Weapon.IsPistol || gun.Weapon.OneHandOnly ? Hold.Pistol : gun.Weapon.Class == 2 ? Hold.MachineGun : Hold.Rifle;

	/// <summary>Take something in the hands, or nothing.</summary>
	/// <param name="other">How to hold what isn't from this game.</param>
	public void Take( GunKind gun, Hold? other = null )
	{
		var hold = other ?? HoldOf( gun );
		bool changed = Gun != gun;
		Gun = gun;
		if ( _wantedHold == hold )
		{
			if ( changed && gun is not null ) Gesticulate( Gesture.Raise + Low );
			return;
		}
		if ( Mount?.Moves.GetValueOrDefault( hold ) is not { } clips ) return;
		_wantedHold = hold;
		_ = Load( hold, clips );
	}

	/// <summary>After the body got another model.</summary>
	public void Reset() => (_wantedHold, _clips) = (null, null);

	async Task Load( Hold hold, SoldierClips clips )
	{
		var graph = await clips.LoadAsync();
		if ( Mount?.Deaths is { } deaths ) await deaths.PrepareAsync();
		if ( _wantedHold != hold || !body.IsValid() || graph is null ) return;
		body.Animation.Graph = graph;
		(_hold, _clips) = (hold, clips);
		_time = 0;
		_gesturing = false;
		if ( hold != Hold.Hands ) Gesticulate( Gesture.Raise + Low );
	}

	public void Update( in FigureState state )
	{
		if ( !IsReady ) return;
		Move( state );
		Act( state );
		Look( state );
	}

	void Move( in FigureState state )
	{
		float speed = state.Velocity.WithZ( 0 ).Length;
		(_moves, _down) = (state.Moves, state.IsDown);
		var pose = Choose( state, speed );
		_wasInAir = state.InAir;
		_stance = state.Stance;

		float length = LengthOf( _pose );
		if ( pose != _pose && _clips.Poses.ContainsKey( pose ) )
		{
			// The same stride goes on in another direction
			_time = Strides( pose ) && Strides( _pose ) && length > 0 ? _time / length * LengthOf( pose ) : 0;
			_pose = pose;
			length = LengthOf( pose );
		}
		if ( !_clips.Poses.TryGetValue( _pose, out var clip ) ) return;
		float made = state.Climbs ? MathF.Abs( state.Velocity.z ) : speed, own = clip.Speed;
		_time += Time.Delta * (Strides( _pose ) && own > 1 ? Math.Clamp( made / own, 0, 2.5f ) : 1);
		if ( length > 0 ) _time = clip.Looping || Strides( _pose ) ? _time % length : MathF.Min( _time, length );
		Set( SoldierGraph.Pose, clip, _time );
	}

	/// <summary>A pose that goes as fast as the soldier does.</summary>
	static bool Strides( Pose pose ) => pose is >= Pose.Run and <= Pose.WalkRight or >= Pose.CrouchRun and <= Pose.CrouchRunRight or >= Pose.Crawl and <= Pose.CrawlRight or >= Pose.DownCrawl and <= Pose.DownCrawlRight or Pose.Climb or Pose.ClimbDown or Pose.Sprint;

	float LengthOf( Pose pose ) => _clips.Poses.TryGetValue( pose, out var clip ) ? clip.Duration : 0;

	void Set( string parameter, ZoneAnimation clip, float time )
	{
		body.Animation.Parameters.Set( parameter, clip.Name );
		body.Animation.Parameters.Set( ClipGraph.TimeOf( clip.Name ), clip.Duration > 0 ? Math.Clamp( time / clip.Duration, 0, 1 ) : 0 );
	}

	Pose Choose( in FigureState state, float speed )
	{
		if ( state.Climbs ) return state.Velocity.z < -1 ? Pose.ClimbDown : Pose.Climb;
		if ( state.IsDown ) return state.Moves ? Pose.DownCrawl + Direction( state ) : Pose.Down;
		if ( state.InAir && state.Stance == Stance.Standing ) return _pose is Pose.Jump or Pose.RunJump ? _pose : speed > RunJumpSpeed ? Pose.RunJump : Pose.Jump;
		if ( state.Moves && state.Sprints && state.Stance == Stance.Standing ) return Pose.Sprint;
		if ( state.Moves )
			return state.Stance switch { Stance.Prone => Pose.Crawl, Stance.Crouched => Pose.CrouchRun, _ => state.Aims ? Pose.Walk : Pose.Run } + Direction( state );
		if ( _wasInAir && state.Stance == Stance.Standing ) return _pose == Pose.RunJump ? Pose.RunLand : Pose.Land;
		if ( _pose is Pose.Land or Pose.RunLand && state.Stance == Stance.Standing && _time < LengthOf( _pose ) ) return _pose;
		return state.Stance switch { Stance.Prone => Pose.Prone, Stance.Crouched => state.Aims ? Pose.CrouchAim : Pose.Crouch, _ => state.Aims ? Pose.StandAim : Pose.Stand };
	}

	/// <summary>Forward, back, left or right.</summary>
	int Direction( in FigureState state )
	{
		var way = body.WorldRotation.Inverse * state.Velocity;
		// Going straight wins over going sideways, like with the keys in the game
		return MathF.Abs( way.x ) * 1.2f >= MathF.Abs( way.y ) ? way.x >= 0 ? 0 : 1 : way.y > 0 ? 2 : 3;
	}

	void Look( in FigureState state )
	{
		var parameters = body.Animation.Parameters;
		bool lies = state.Stance == Stance.Prone;
		parameters.Set( SoldierGraph.Pitch, Math.Clamp( state.Eyes.pitch, lies ? -40 : -80, lies ? 20 : 80 ) );
		// Someone on the ground turns as a whole, others twist first and then move their feet
		float off = MathX.DeltaDegrees( state.Yaw, state.Eyes.yaw );
		_whole = _whole.Approach( lies ? 1 : 0, Time.Delta * 4 );
		body.LocalRotation = Rotation.FromYaw( off * _whole );
		parameters.Set( SoldierGraph.Yaw, Math.Clamp( off * (1 - _whole), -80, 80 ) );
		parameters.Set( SoldierGraph.Aim, _pose is Pose.Climb or Pose.ClimbDown ? 0f : 1f );
	}

	// What the arms do

	/// <summary>Which of three gestures goes with how the soldier stands.</summary>
	int Low => (int)_stance;
	static bool IsReload( Gesture gesture ) => gesture is >= Gesture.Reload and <= Gesture.ProneLightReload or Gesture.DownReload;

	void Act( in FigureState state )
	{
		if ( state.Reload > 0 && _hold is (Hold.Rifle or Hold.Pistol or Hold.Launcher or Hold.Pair or Hold.MachineGun) )
		{
			var wanted = _down ? Gesture.DownReload : (_hold == Hold.Rifle && Gun is { IsAutomatic: true } ? Gesture.LightReload : Gesture.Reload) + Low;
			// From where the arms are already, for someone who crouches in the middle of it
			if ( !_gesturing || _gesture != wanted ) Gesticulate( wanted, state.ReloadsByRound ? 0 : state.Reload, _gesturing && IsReload( _gesture ) );
			else if ( _gestureTime >= _gestureLength ) _gestureTime = state.ReloadsByRound ? _gestureLength * 0.4f : _gestureLength;
		}
		// Only guns that shoot by themselves stop in the middle of it
		else if ( _gesturing && (IsReload( _gesture ) || _gestureTime >= _gestureLength || _gesture <= Gesture.ProneFire && _hold == Hold.Rifle && _sinceShot > ShotLength) ) _gesturing = false;

		_gestureTime += Time.Delta;
		_gestureWeight = _gestureWeight.Approach( _gesturing ? 1 : 0, Time.Delta / GestureBlend );
		if ( _clips.Gestures.TryGetValue( _gesture, out var clip ) ) Set( SoldierGraph.Gesture, clip, _gestureLength > 0 ? _gestureTime / _gestureLength * clip.Duration : 0 );
		body.Animation.Parameters.Set( SoldierGraph.GestureWeight, _gestureWeight );
	}

	/// <summary>Shoot, or throw.</summary>
	public void Shoot()
	{
		if ( !IsReady ) return;
		_sinceShot = 0;
		// The game keeps the arms still for those who shoot while they run
		if ( _moves && _stance == Stance.Standing && _hold is not (Hold.Grenade or Hold.Knife) ) return;
		var first = Gesture.Fire;
		if ( _hold == Hold.Rifle && Gun is { } gun ) first = gun.Weapon.BoltAction ? Gesture.BoltFire : gun.IsAutomatic ? Gesture.Fire : Gesture.SingleFire;
		Gesticulate( _down ? Gesture.DownFire : first + Low );
	}

	public void Strike()
	{
		if ( IsReady ) Gesticulate( Gesture.Strike + Low );
	}

	/// <param name="length">How long to take, or 0 for as long as the animation is.</param>
	/// <param name="goOn">From where the arms are already.</param>
	void Gesticulate( Gesture gesture, float length = 0, bool goOn = false )
	{
		if ( _clips is null || !_clips.Gestures.TryGetValue( gesture, out var clip ) ) return;
		float done = goOn && _gestureLength > 0 ? _gestureTime / _gestureLength : 0;
		_gesture = gesture;
		_gestureLength = length > 0 ? length : clip.Duration;
		_gestureTime = done * _gestureLength;
		_gesturing = true;
	}

	/// <summary>Where something in the hand goes.</summary>
	public Transform? Hand => body.IsValid() && body.TryGetBoneTransform( HandBone, out var hand ) ? hand.WithScale( 1 ) : null;
	public Transform? LeftHand => PlaceOf( LeftHandBone );
	public Transform? PlaceOf( string bone ) => body.IsValid() && body.TryGetBoneTransform( bone, out var place ) ? place.WithScale( 1 ) : null;
}
