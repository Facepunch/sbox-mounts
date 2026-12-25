using WorldAtWar.Formats;
using Sandbox.Movement;

namespace WorldAtWar;

/// <summary>
/// Shows a player as someone from the game, moving like they do there. The player's own avatar stays where it is,
/// as other things count on it, but can't be seen.
/// </summary>
[Hide]
public sealed partial class SurvivorBody : Component
{
	const float Moving = 8, AirTime = 0.12f, RunJumpSpeed = 120, SprintSpeed = 230;
	const string HandBone = "tag_weapon_right", WristBone = "j_wrist_ri";

	PlayerController _player;
	SkinnedModelRenderer _body;
	readonly Dictionary<SkinnedModelRenderer, ModelRenderer.ShadowRenderType> _hidden = [];
	SurvivorKind _kind;
	SurvivorClips _clips;
	/// <summary>Everything has to be found again when the game gets mounted again.</summary>
	object _mounted;
	Hold? _wantedHold;
	Hold _hold;
	bool _ready;
	/// <summary>Kept here, as the engine turns the body off before it tells that a player is gone.</summary>
	bool _shown;

	Pose _pose;
	float _whole, _time;
	bool _wasInAir, _moves;
	Stance _stance;
	BaseCombatWeapon _weapon;
	GameObject _held;
	Transform _heldPlace;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal bool IsShown => _ready && _shown && _body.IsValid() && _clips is not null;

	protected override void OnStart() => _player = GetComponent<PlayerController>();

	protected override void OnUpdate()
	{
		// People in the game never sit
		if ( !_player.IsValid() || !_player.Renderer.IsValid() || Mount is not { IsMounted: true, Moves.Count: > 0 } mount || SurvivorSystem.Of( _player ) is not { } kind || _player.Mode is SitMoveMode )
		{
			Hide();
			return;
		}
		if ( _mounted != mount.Moves )
		{
			_mounted = mount.Moves;
			_ready = false;
			(_kind, _clips, _wantedHold) = (null, null, null);
		}
		if ( kind.Who != _kind?.Who )
		{
			// The one from before stays until the new one is there
			_kind = kind;
			_ = Dress( kind );
		}
		if ( !_ready )
		{
			Hide();
			return;
		}
		_weapon = _player.GetComponent<BaseInventoryComponent>()?.ActiveItem as BaseCombatWeapon;
		var hold = HoldOf( _weapon );
		if ( _wantedHold != hold )
		{
			_wantedHold = hold;
			_ = Take( hold, mount.Moves[hold] );
		}
		if ( _clips is null ) return;
		_body.Enabled = _shown = true;
		if ( !_body.Animation.IsValid ) return;
		Move();
		Act();
		Look();
	}

	async Task Dress( SurvivorKind kind )
	{
		var model = await SurvivorKind.LoadAsync( kind.Model );
		if ( !this.IsValid() || !_player.IsValid() || _kind != kind || !model.IsValid() || model.IsError ) return;
		if ( !_body.IsValid() )
		{
			// Under the avatar, so that everything that hides that from its own player hides this too
			var place = new GameObject( _player.Renderer.GameObject, true, "World at War Body" );
			place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_body = place.AddComponent<SkinnedModelRenderer>( false );
			_body.UseAnimGraph = true;
		}
		_body.Model = model;
		_wantedHold = null;
		_ready = true;
	}

	/// <summary>Get the poses for another kind of weapon.</summary>
	async Task Take( Hold hold, SurvivorClips clips )
	{
		var graph = await clips.LoadAsync();
		if ( !this.IsValid() || _wantedHold != hold || !_body.IsValid() || graph is null ) return;
		_body.Animation.Graph = graph;
		(_hold, _clips) = (hold, clips);
		_time = 0;
		_gesturing = false;
		if ( _stance is Stance.Standing or Stance.Crouched && hold is Hold.Rifle or Hold.Pistol ) Gesticulate( Gesture.Raise );
	}

	static Hold HoldOf( BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() || weapon is Knife ) return Hold.Hands;
		if ( weapon is Throwable ) return Hold.Grenade;
		var type = weapon.HoldType ?? "";
		if ( weapon is Gun ) return type == "shoulder" ? Hold.Launcher : type.StartsWith( "pistol" ) ? Hold.Pistol : Hold.Rifle;
		bool has( params string[] words ) => words.Any( x => type.Contains( x, StringComparison.OrdinalIgnoreCase ) );
		return has( "pistol" ) ? Hold.Pistol : has( "rpg", "shoulder" ) ? Hold.Launcher : type == "" || has( "melee", "punch", "none", "item" ) ? Hold.Hands : Hold.Rifle;
	}

	void Move()
	{
		var move = _player.Mode as SprintMove;
		// Sandbox's own movement knows no lying down, but those who are down do
		var stance = ZombiesMode.IsDown( _player ) ? Stance.Down : move?.Stance ?? (_player.IsDucking ? Stance.Crouched : Stance.Standing);
		var velocity = _player.Velocity;
		float speed = velocity.WithZ( 0 ).Length;
		bool inAir = !_player.IsOnGround && _player.TimeSinceGrounded > AirTime;
		_moves = speed > Moving && _player.WishVelocity.Length > 1;
		var pose = Choose( move, stance, velocity, speed, inAir );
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
		Set( SurvivorGraph.Pose, clip, _time );
	}

	/// <summary>A pose that goes as fast as the player does.</summary>
	static bool Strides( Pose pose ) => pose is >= Pose.Run and <= Pose.Sprint or >= Pose.CrouchRun and <= Pose.CrouchRunRight or >= Pose.Crawl and <= Pose.CrawlRight or Pose.Climb;

	float LengthOf( Pose pose ) => _clips.Poses.TryGetValue( pose, out var clip ) ? clip.Duration : 0;

	void Set( string parameter, ZoneAnimation clip, float time )
	{
		_body.Animation.Parameters.Set( parameter, clip.Name );
		_body.Animation.Parameters.Set( ClipGraph.TimeOf( clip.Name ), clip.Duration > 0 ? Math.Clamp( time / clip.Duration, 0, 1 ) : 0 );
	}

	Pose Choose( SprintMove move, Stance stance, Vector3 velocity, float speed, bool inAir )
	{
		if ( _player.Mode is MoveModeLadder ) return Pose.Climb;
		if ( stance == Stance.Down ) return ZombiesMode.IsOut( _player ) ? Pose.BledOut : Pose.Down;
		if ( _player.Mode is not MoveModeWalk ) return Pose.Swim;
		if ( inAir && stance == Stance.Standing ) return _pose is Pose.Jump or Pose.RunJump ? _pose : speed > RunJumpSpeed ? Pose.RunJump : Pose.Jump;
		// Going down and getting up have to be seen, even by those who go on right away
		if ( _pose == Pose.CrouchToProne && stance == Stance.Prone && !_moves && _time < LengthOf( _pose ) ) return _pose;
		if ( _pose == Pose.ProneToCrouch && stance != Stance.Prone && !_moves && _time < LengthOf( _pose ) ) return _pose;

		bool aims = _weapon is Gun { IsAiming: true };
		if ( _moves )
		{
			if ( stance == Stance.Standing && (move is null ? speed > (_player.WalkSpeed + _player.RunSpeed) / 2 : IsProxy ? speed > SprintSpeed : move.IsSprinting) ) return Pose.Sprint;
			return stance switch { Stance.Prone => Pose.Crawl, Stance.Crouched => Pose.CrouchRun, _ => aims ? Pose.Walk : Pose.Run } + Direction( velocity );
		}
		if ( _wasInAir && stance == Stance.Standing ) return _pose == Pose.RunJump ? Pose.RunLand : Pose.Land;
		if ( _pose is Pose.Land or Pose.RunLand && stance == Stance.Standing && _time < LengthOf( _pose ) ) return _pose;
		if ( stance != _stance && stance == Stance.Prone ) return Pose.CrouchToProne;
		if ( stance != _stance && _stance == Stance.Prone ) return Pose.ProneToCrouch;
		return stance switch { Stance.Prone => Pose.Prone, Stance.Crouched => aims ? Pose.CrouchAim : Pose.Crouch, _ => aims ? Pose.StandAim : Pose.Stand };
	}

	/// <summary>Forward, back, left or right.</summary>
	int Direction( Vector3 velocity )
	{
		var way = _body.WorldRotation.Inverse * velocity;
		// Going straight wins over going sideways, like with the keys in the game
		return MathF.Abs( way.x ) * 1.2f >= MathF.Abs( way.y ) ? way.x >= 0 ? 0 : 1 : way.y > 0 ? 2 : 3;
	}

	void Look()
	{
		var parameters = _body.Animation.Parameters;
		var eyes = _player.EyeAngles;
		bool free = _pose is Pose.Swim or Pose.Climb or Pose.BledOut or Pose.CrouchToProne or Pose.ProneToCrouch;
		parameters.Set( SurvivorGraph.Pitch, Math.Clamp( eyes.pitch, _stance == Stance.Prone ? -40 : -80, _stance == Stance.Prone ? 20 : 80 ) );
		// Someone on the ground turns as a whole, others twist first and then move their feet
		float off = MathX.DeltaDegrees( _player.Renderer.WorldRotation.Yaw(), eyes.yaw );
		_whole = _whole.Approach( _stance is Stance.Prone or Stance.Down ? 1 : 0, Time.Delta * 4 );
		_body.LocalRotation = Rotation.FromYaw( off * _whole );
		// Sandbox's avatar may get moved down to lie flat, which this one doesn't need
		_body.WorldPosition = _player.WorldPosition;
		parameters.Set( SurvivorGraph.Yaw, Math.Clamp( off * (1 - _whole), -80, 80 ) );
		parameters.Set( SurvivorGraph.Aim, free ? 0f : 1f );
	}

	protected override void OnPreRender()
	{
		if ( !IsShown ) return;
		_body.WorldPosition = _player.WorldPosition;
		foreach ( var renderer in _player.Renderer.GameObject.Children.Select( x => x.GetComponent<SkinnedModelRenderer>() ).Append( _player.Renderer ) )
		{
			// Weapons are further down, in the hands
			if ( !renderer.IsValid() || renderer == _body ) continue;
			if ( _hidden.TryAdd( renderer, renderer.RenderType ) ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			if ( renderer.SceneObject.IsValid() ) renderer.SceneObject.RenderingEnabled = false;
		}
		Carry();
	}

	/// <summary>Put the weapon in this body's hand instead of the avatar's.</summary>
	void Carry()
	{
		HoldBottle();
		if ( !_weapon.IsValid() || !_weapon.WorldModel.IsValid() ) return;
		_weapon.WorldModel.Enabled = !ZombiesMode.IsDrinking( _player ) && !ZombiesMode.IsHelping( _player ) && !ZombiesMode.IsOut( _player );
		if ( !_body.TryGetBoneTransform( HandBone, out var hand ) ) return;
		if ( _held != _weapon.WorldModel ) (_held, _heldPlace) = (_weapon.WorldModel, _weapon.WorldModel.LocalTransform);
		var place = _weapon is Held ? hand.WithScale( 1 ) : hand.WithScale( 1 ).ToWorld( _heldPlace );
		// Other weapons aren't made around their grip, but they are right for the avatar's hand. Hold them as far from the wrist as there.
		if ( _weapon is not Held && _body.TryGetBoneTransform( WristBone, out var wrist ) && _player.Renderer.TryGetBoneTransform( "hand_R", out var theirs ) && _player.Renderer.TryGetBoneTransform( "hold_R", out var hold ) )
			place.Position = wrist.Position - place.Rotation * (hold.ToWorld( _heldPlace ).Rotation.Inverse * (theirs.Position - hold.ToWorld( _heldPlace ).Position));
		_held.WorldTransform = place;
	}

	void Hide()
	{
		if ( !_shown ) return;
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

		corpse.Tags.Add( WarZombie.PassableTag );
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
