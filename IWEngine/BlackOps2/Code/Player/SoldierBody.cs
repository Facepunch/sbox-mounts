using BlackOps2.Formats;
using Sandbox.Movement;

namespace BlackOps2;

/// <summary>
/// Shows a player as someone from the game, moving like they do there. The player's own avatar stays where it is,
/// as other things count on it, but can't be seen.
/// </summary>
[Hide]
public sealed class SoldierBody : Component
{
	const float Moving = 8, AirTime = 0.12f, RunJumpSpeed = 120, SprintSpeed = 230, GestureBlend = 0.12f, ShotLength = 0.3f, TurnSpeed = 40;
	/// <summary>A pose that takes a while, like getting up, is over once the player goes somewhere.</summary>
	static bool IsStep( Pose pose ) => pose is Pose.StandToCrouch or Pose.CrouchToStand or Pose.CrouchToProne or Pose.ProneToCrouch or Pose.ProneToStand or Pose.Land or Pose.RunLand or Pose.DiveLand or Pose.StandToDown or Pose.CrouchToDown or Pose.ProneToDown or Pose.DownToStand;

	PlayerController _player;
	SkinnedModelRenderer _body;
	readonly Dictionary<SkinnedModelRenderer, ModelRenderer.ShadowRenderType> _hidden = [];
	Soldier _soldier = Soldier.Avatar;
	SoldierClips _clips;
	/// <summary>Everything has to be found again when the game gets mounted again.</summary>
	object _mounted;
	Hold? _wantedHold;
	Hold _hold;
	bool _ready;

	Pose _pose;
	Gesture _gesture;
	float _whole, _time, _gestureTime, _gestureLength, _gestureWeight, _lastYaw, _turn;
	bool _gesturing, _wasInAir;
	Stance _stance;
	BaseCombatWeapon _weapon;
	GameObject _held;
	Transform _heldPlace;
	TimeSince _sinceShot = 10, _sinceTurn = 10;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	/// <summary>Kept here, as the engine turns the body off before it tells that a player is gone.</summary>
	bool _shown;
	internal bool IsShown => _ready && _shown && _body.IsValid();

	const float ShareEvery = 5;
	RealTimeSince _sinceShared = 0;
	/// <summary>Who this player wants to be. Empty leaves it to the server.</summary>
	internal string Wish { get; set; } = "";

	/// <summary>Said again now and then, for those that join later.</summary>
	void ShareWish()
	{
		var wish = MovementSystem.MyCharacter ?? "";
		if ( wish == Wish && (wish == "" || _sinceShared < ShareEvery) ) return;
		Wish = wish;
		_sinceShared = 0;
		if ( Networking.IsActive ) MovementSystem.ShareCharacter( _player, wish );
	}

	protected override void OnStart() => _player = GetComponent<PlayerController>();

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || !_player.Renderer.IsValid() || Mount is not { IsMounted: true, Clips.Count: > 0 } mount )
		{
			Hide();
			return;
		}
		if ( !IsProxy ) ShareWish();
		var soldier = Soldiers.Of( mount, _player, Wish );
		if ( soldier != _soldier || _mounted != mount.Clips )
		{
			if ( _mounted != mount.Clips )
			{
				_mounted = mount.Clips;
				_ready = false;
				_clips = null;
				_wantedHold = null;
			}
			_soldier = soldier;
			// The one from before stays until the new one is there
			if ( Soldiers.ModelOf( mount, soldier ) is { } model ) _ = Dress( soldier, model );
			else _ready = false;
		}
		// People in the game never sit
		if ( _soldier == Soldier.Avatar || !_ready || _player.Mode is SitMoveMode )
		{
			Hide();
			return;
		}

		_weapon = _player.GetComponent<BaseInventoryComponent>()?.ActiveItem as BaseCombatWeapon;
		var hold = HoldOf( _weapon );
		if ( _wantedHold != hold )
		{
			_wantedHold = hold;
			_ = Take( hold, mount.Clips[hold] );
		}
		if ( _clips is null ) return;
		_body.Enabled = _shown = true;
		if ( !_body.Animation.IsValid ) return;
		Move();
		Act();
		Look();
	}

	async Task Dress( Soldier soldier, string path )
	{
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( !this.IsValid() || _soldier != soldier || !model.IsValid() || model.IsError ) return;
		if ( !_body.IsValid() )
		{
			// Under the avatar, so that everything that hides that from its own player hides this too
			var place = new GameObject( _player.Renderer.GameObject, true, "Black Ops II Body" );
			place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_body = place.AddComponent<SkinnedModelRenderer>( false );
			_body.UseAnimGraph = true;
		}
		_body.Model = model;
		if ( _clips is not null ) _wantedHold = null;
		_ready = true;
	}

	/// <summary>Get the poses for another kind of weapon.</summary>
	async Task Take( Hold hold, SoldierClips clips )
	{
		var graph = await clips.LoadAsync();
		if ( !this.IsValid() || _wantedHold != hold || !_body.IsValid() || graph is null ) return;
		_body.Animation.Graph = graph;
		(_hold, _clips) = (hold, clips);
		_time = 0;
		Gesticulate( _stance == Stance.Prone ? Gesture.ProneRaise : Gesture.Raise );
	}

	static Hold HoldOf( BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() ) return Hold.Hands;
		if ( weapon is Gun { Kind: { } kind } ) return kind.Weapon.Class switch { 4 or 13 => Hold.Pistol, _ when weapon.HoldType == "shoulder" => Hold.Launcher, _ => Hold.Rifle };
		var type = weapon.HoldType ?? "";
		bool Has( params string[] words ) => words.Any( x => type.Contains( x, StringComparison.OrdinalIgnoreCase ) );
		return Has( "pistol" ) ? Hold.Pistol : Has( "rpg", "shoulder" ) ? Hold.Launcher : type == "" || Has( "melee", "punch", "none", "item" ) ? Hold.Hands : Hold.Rifle;
	}

	void Move()
	{
		var move = _player.Mode as SoldierMove;
		var stance = move?.Stance ?? (_player.IsDucking ? Stance.Crouched : Stance.Standing);
		var velocity = _player.Velocity;
		float speed = velocity.WithZ( 0 ).Length;
		bool inAir = !_player.IsOnGround && _player.TimeSinceGrounded > AirTime, moves = speed > Moving && _player.WishVelocity.Length > 1;
		var pose = Choose( move, stance, velocity, speed, inAir, moves );
		_wasInAir = inAir;
		_stance = stance;

		float length = LengthOf( _pose );
		if ( pose != _pose && _clips.Poses.ContainsKey( pose ) )
		{
			// The same stride goes on in another direction
			_time = Strides( pose ) && Strides( _pose ) && length > 0 ? _time / length * LengthOf( pose ) : 0;
			_pose = pose;
			length = LengthOf( pose );
		}
		if ( !_clips.Poses.TryGetValue( _pose, out var clip ) ) return;
		float made = _player.Mode is MoveModeLadder ? velocity.z : speed;
		_time += Time.Delta * (Strides( _pose ) && clip.Speed > 1 ? Math.Clamp( made / clip.Speed, -2.5f, 2.5f ) : 1);
		if ( length > 0 ) _time = clip.Looping ? (_time % length + length) % length : MathF.Min( _time, length );
		Set( SoldierGraph.Pose, clip, _time );
	}

	static bool Strides( Pose pose ) => pose is >= Pose.Run and <= Pose.HeavySprint or >= Pose.CrouchRun and <= Pose.CrouchRunRight or >= Pose.Crawl and <= Pose.CrawlRight or >= Pose.DownCrawl and <= Pose.DownCrawlRight or Pose.Climb;

	float LengthOf( Pose pose ) => _clips.Poses.TryGetValue( pose, out var clip ) ? clip.Duration : 0;

	void Set( string parameter, ZoneAnimation clip, float time )
	{
		_body.Animation.Parameters.Set( parameter, clip.Name );
		_body.Animation.Parameters.Set( ClipGraph.TimeOf( clip.Name ), clip.Duration > 0 ? Math.Clamp( time / clip.Duration, 0, 1 ) : 0 );
	}

	Pose Choose( SoldierMove move, Stance stance, Vector3 velocity, float speed, bool inAir, bool moves )
	{
		if ( _player.Mode is MoveModeLadder ) return Pose.Climb;
		if ( _player.Mode is not MoveModeWalk ) return Pose.Fall;
		if ( stance == Stance.Down )
		{
			if ( ZombiesMode.IsOut( _player ) ) return Pose.BledOut;
			if ( _stance != Stance.Down ) return _stance switch { Stance.Standing => Pose.StandToDown, Stance.Crouched => Pose.CrouchToDown, _ => Pose.ProneToDown };
			if ( _pose is Pose.StandToDown or Pose.CrouchToDown or Pose.ProneToDown && _time < LengthOf( _pose ) ) return _pose;
			return moves ? Pose.DownCrawl + Direction( velocity ) : Pose.Down;
		}
		if ( stance == Stance.Diving ) return !_player.IsOnGround || _pose != Pose.DiveLand && _stance != Stance.Diving ? Pose.Dive : Pose.DiveLand;
		if ( inAir && stance == Stance.Standing ) return _pose is Pose.Jump or Pose.RunJump ? _pose : velocity.z > 0 || _pose != Pose.Fall && !_wasInAir ? speed > RunJumpSpeed ? Pose.RunJump : Pose.Jump : _pose;

		if ( moves )
		{
			bool aims = _weapon is Gun { IsAiming: true };
			if ( stance == Stance.Standing && (move is not null && !IsProxy ? move.IsSprinting : speed > SprintSpeed) )
				return _hold != Hold.Rifle || _weapon is not Gun { Kind: { } kind } ? Pose.Sprint : kind.Weapon.Class switch { 2 => Pose.LightSprint, 1 => Pose.HeavySprint, _ => Pose.Sprint };
			var start = stance switch { Stance.Prone => Pose.Crawl, Stance.Crouched => Pose.CrouchRun, _ => aims ? Pose.Walk : Pose.Run };
			return start + Direction( velocity );
		}

		if ( ZombiesMode.IsHelping( _player ) ) return stance switch { Stance.Prone => Pose.ProneHelp, Stance.Crouched => Pose.CrouchHelp, _ => Pose.Help };
		if ( _wasInAir && stance == Stance.Standing ) return _pose == Pose.RunJump ? Pose.RunLand : Pose.Land;
		if ( stance != _stance )
			return (_stance, stance) switch
			{
				(Stance.Down, _ ) => Pose.DownToStand,
				(Stance.Standing, Stance.Crouched ) => Pose.StandToCrouch,
				(Stance.Crouched, Stance.Standing ) => Pose.CrouchToStand,
				(Stance.Prone, Stance.Crouched ) => Pose.ProneToCrouch,
				(Stance.Prone, Stance.Standing ) => Pose.ProneToStand,
				(Stance.Diving, _ ) => _pose,
				_ => Pose.CrouchToProne
			};
		if ( IsStep( _pose ) && _time < LengthOf( _pose ) ) return _pose;

		// The feet have to step along when the body turns
		float yaw = _player.Renderer.WorldRotation.Yaw(), turned = MathX.DeltaDegrees( _lastYaw, yaw ) / MathF.Max( Time.Delta, 0.001f );
		_lastYaw = yaw;
		_turn = MathX.Lerp( _turn, turned, MathF.Min( 1, Time.Delta * 10 ) );
		if ( MathF.Abs( _turn ) > TurnSpeed ) _sinceTurn = 0;
		if ( stance == Stance.Standing && _sinceTurn < 0.15f ) return _turn > 0 ? Pose.TurnLeft : Pose.TurnRight;
		bool still = _weapon is Gun { IsAiming: true };
		return stance switch { Stance.Prone => still ? Pose.ProneAim : Pose.Prone, Stance.Crouched => still ? Pose.CrouchAim : Pose.Crouch, _ => still ? Pose.StandAim : Pose.Stand };
	}

	/// <summary>Forward, back, left or right.</summary>
	int Direction( Vector3 velocity )
	{
		var way = _body.WorldRotation.Inverse * velocity;
		// Going straight wins over going sideways, like with the keys in the game
		return MathF.Abs( way.x ) * 1.2f >= MathF.Abs( way.y ) ? way.x >= 0 ? 0 : 1 : way.y > 0 ? 2 : 3;
	}

	void Act()
	{
		// Our own guns say when they shoot; others are only known to be used by the one who has them
		if ( !IsProxy && _weapon.IsValid() && _weapon is not Gun && Input.Pressed( "attack1" ) ) Shoot();
		int low = _stance switch { Stance.Prone or Stance.Diving => 2, Stance.Crouched => 1, _ => 0 };
		bool reloading = _weapon.IsValid() && _weapon.IsReloading && _hold != Hold.Hands;
		if ( reloading )
		{
			var first = (_weapon as Gun)?.Kind?.Weapon.Class switch { 3 when _hold == Hold.Rifle => Gesture.ShotgunReload, 1 when _hold == Hold.Rifle => Gesture.HeavyReload, _ => Gesture.Reload };
			if ( _stance == Stance.Down )
			{
				if ( !_gesturing || _gesture != Gesture.DownReload ) Gesticulate( Gesture.DownReload, _weapon.IncrementalReloading ? 0 : _weapon.ReloadTime );
			}
			else if ( !_gesturing || _gesture != first + low ) Gesticulate( first + low, _weapon.IncrementalReloading ? 0 : _weapon.ReloadTime, _gesturing && _gesture >= Gesture.Reload && _gesture < Gesture.Raise );
			else if ( _gestureTime >= _gestureLength ) _gestureTime = _weapon.IncrementalReloading ? _gestureLength * 0.4f : _gestureLength;
		}
		else if ( _gesturing && (_gesture is >= Gesture.Reload and < Gesture.Raise || _gestureTime >= _gestureLength || _gesture <= Gesture.ProneFire && _hold == Hold.Rifle && _sinceShot > ShotLength) ) _gesturing = false;
		// The arms swing along with a sprint
		if ( _pose is Pose.Sprint or Pose.LightSprint or Pose.HeavySprint or Pose.Dive ) _gesturing = false;

		_gestureTime += Time.Delta;
		_gestureWeight = _gestureWeight.Approach( _gesturing ? 1 : 0, Time.Delta / GestureBlend );
		if ( _clips.Gestures.TryGetValue( _gesture, out var clip ) ) Set( SoldierGraph.Gesture, clip, _gestureLength > 0 ? _gestureTime / _gestureLength * clip.Duration : 0 );
		_body.Animation.Parameters.Set( SoldierGraph.GestureWeight, _gestureWeight );
	}

	internal void Shoot()
	{
		if ( !IsShown || _clips is null ) return;
		_sinceShot = 0;
		if ( _stance == Stance.Down ) Gesticulate( Gesture.DownFire );
		else Gesticulate( Gesture.Fire + _stance switch { Stance.Prone or Stance.Diving => 2, Stance.Crouched => 1, _ => 0 } );
	}

	internal Soldier Who => _soldier;

	GameObject _bottle;
	TimeUntil _drunk;

	/// <summary>Drink something, with the bottle in hand instead of the weapon.</summary>
	internal async void Drink( string bottle, float length )
	{
		if ( !IsShown || _clips is null ) return;
		Gesticulate( Gesture.Drink, length );
		_drunk = length;
		if ( bottle is null || await ModelLoader.LoadPreparedAsync( bottle ) is not { IsValid: true, IsError: false } model || !this.IsValid() || _drunk ) return;
		_bottle?.Destroy();
		_bottle = new GameObject( _body.GameObject, true, "Bottle" );
		_bottle.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_bottle.AddComponent<ModelRenderer>().Model = model;
	}

	internal void Slash()
	{
		if ( IsShown && _clips is not null ) Gesticulate( Gesture.Slash + _stance switch { Stance.Prone or Stance.Diving => 2, Stance.Crouched => 1, _ => 0 } );
	}

	/// <summary>Pull the pin of a grenade, or throw it.</summary>
	internal void Throw( bool lets, float length )
	{
		if ( IsShown && _clips is not null && _stance != Stance.Down ) Gesticulate( (lets ? Gesture.Throw : Gesture.PullPin) + _stance switch { Stance.Prone or Stance.Diving => 2, Stance.Crouched => 1, _ => 0 }, length );
	}

	/// <param name="length">How long to take, or 0 for as long as the animation is.</param>
	/// <param name="goOn">From where the arms are already.</param>
	void Gesticulate( Gesture gesture, float length = 0, bool goOn = false )
	{
		if ( !_clips.Gestures.TryGetValue( gesture, out var clip ) || _hold == Hold.Hands && gesture is >= Gesture.Reload and < Gesture.Slash ) return;
		float done = goOn && _gestureLength > 0 ? _gestureTime / _gestureLength : 0;
		_gesture = gesture;
		_gestureLength = length > 0 ? length : clip.Duration;
		_gestureTime = done * _gestureLength;
		_gesturing = true;
	}

	void Look()
	{
		var parameters = _body.Animation.Parameters;
		var eyes = _player.EyeAngles;
		bool free = _pose is Pose.Fall or Pose.Climb or Pose.Dive or Pose.DiveLand or Pose.StandToDown or Pose.CrouchToDown or Pose.ProneToDown or Pose.DownToStand or Pose.BledOut;
		parameters.Set( SoldierGraph.Pitch, Math.Clamp( eyes.pitch, _stance == Stance.Prone ? -40 : -80, _stance == Stance.Prone ? 20 : 80 ) );
		// Someone on the ground turns as a whole, others twist first and then move their feet
		float off = MathX.DeltaDegrees( _player.Renderer.WorldRotation.Yaw(), eyes.yaw );
		_whole = _whole.Approach( _stance is Stance.Prone or Stance.Diving or Stance.Down ? 1 : 0, Time.Delta * 4 );
		_body.LocalRotation = Rotation.FromYaw( off * _whole );
		parameters.Set( SoldierGraph.Yaw, Math.Clamp( off * (1 - _whole), -80, 80 ) );
		parameters.Set( SoldierGraph.Aim, free ? 0f : 1f );
	}

	protected override void OnPreRender()
	{
		if ( !IsShown || _clips is null ) return;
		foreach ( var renderer in _player.Renderer.GameObject.Children.Select( x => x.GetComponent<SkinnedModelRenderer>() ).Append( _player.Renderer ) )
		{
			// Weapons are further down, in the hands
			if ( !renderer.IsValid() || renderer == _body ) continue;
			if ( _hidden.TryAdd( renderer, renderer.RenderType ) ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( renderer.SceneObject.IsValid() ) renderer.SceneObject.RenderingEnabled = false;
		}
		Carry();
	}

	const string BottleBone = "tag_weapon_right";

	/// <summary>Put the weapon in this body's hand instead of the avatar's.</summary>
	void Carry()
	{
		if ( _bottle.IsValid() )
		{
			if ( _drunk || _stance == Stance.Down )
			{
				_bottle.Destroy();
				_bottle = null;
			}
			else if ( _body.TryGetBoneTransform( BottleBone, out var grip ) ) _bottle.WorldTransform = grip.WithScale( 1 );
		}
		if ( _weapon.IsValid() && _weapon.WorldModel.IsValid() ) _weapon.WorldModel.Enabled = !_bottle.IsValid() && !ZombiesMode.IsHelping( _player ) && !ZombiesMode.IsOut( _player );
		if ( !_weapon.IsValid() || !_weapon.WorldModel.IsValid() || !_body.TryGetBoneTransform( "tag_weapon_right", out var hand ) ) return;
		if ( _held != _weapon.WorldModel ) (_held, _heldPlace) = (_weapon.WorldModel, _weapon.WorldModel.LocalTransform);
		var place = _weapon is Gun ? hand.WithScale( 1 ) : hand.WithScale( 1 ).ToWorld( _heldPlace );
		// Other weapons aren't made around their grip, but they are right for the avatar's hand. Hold them as far from the wrist as there.
		if ( _weapon is not Gun && _body.TryGetBoneTransform( "j_wrist_ri", out var wrist ) && _player.Renderer.TryGetBoneTransform( "hand_R", out var theirs ) && _player.Renderer.TryGetBoneTransform( "hold_R", out var hold ) )
			place.Position = wrist.Position - place.Rotation * (hold.ToWorld( _heldPlace ).Rotation.Inverse * (theirs.Position - hold.ToWorld( _heldPlace ).Position));
		_held.WorldTransform = place;
	}

	void Hide()
	{
		_shown = false;
		if ( _held.IsValid() ) _held.LocalTransform = _heldPlace;
		_held = null;
		if ( _body.IsValid() ) _body.Enabled = false;
		foreach ( var (renderer, shadow) in _hidden )
		{
			if ( !renderer.IsValid() ) continue;
			renderer.RenderType = shadow;
			if ( renderer.SceneObject.IsValid() ) renderer.SceneObject.RenderingEnabled = true;
		}
		_hidden.Clear();
	}

	protected override void OnDisabled()
	{
		if ( IsShown && _player.IsValid() && _player.Renderer.IsValid() ) BecomeCorpse();
		Hide();
	}

	/// <summary>Sandbox leaves a copy of the avatar behind when a player dies. Make that look like this body.</summary>
	void BecomeCorpse()
	{
		// Its own place is already that of its hips
		const float near = 80;
		var corpse = Scene.Children.LastOrDefault( x => x.Tags.Has( "ragdoll" ) && x.WorldPosition.Distance( _player.WorldPosition ) < near
			&& x.GetComponent<SkinnedModelRenderer>() is { } copy && copy.Model == _player.Renderer.Model );
		if ( !corpse.IsValid() || corpse.GetComponent<ModelPhysics>() is not { } physics ) return;
		var limbs = corpse.GetComponentsInChildren<Rigidbody>().ToArray();
		var velocity = limbs.Length == 0 ? _player.Velocity : limbs.Aggregate( Vector3.Zero, ( sum, x ) => sum + x.Velocity ) / limbs.Length;
		foreach ( var clothing in corpse.Children.Where( x => x.GetComponent<SkinnedModelRenderer>().IsValid() ).ToArray() ) clothing.Destroy();

		corpse.Tags.Add( Zombie.PassableTag );
		var body = corpse.GetComponent<SkinnedModelRenderer>();
		// Its joints would be put together from two different bodies if it still had the old ones
		physics.Model = null;
		body.Model = _body.Model;
		body.RenderType = ModelRenderer.ShadowRenderType.On;
		physics.Model = _body.Model;
		physics.CopyBonesFrom( _body, true );
		foreach ( var limb in corpse.GetComponentsInChildren<Rigidbody>() ) limb.Velocity = velocity;
	}

	protected override void OnDestroy()
	{
		if ( _body.IsValid() ) _body.GameObject.Destroy();
	}
}
