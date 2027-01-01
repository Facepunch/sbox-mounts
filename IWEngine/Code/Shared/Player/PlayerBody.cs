using Sandbox.Movement;

namespace IWEngine;

/// <summary>
/// Shows a player as one of a game's soldiers, moving like they do there. The player's own avatar stays where it is,
/// as other things count on it, but can't be seen.
/// </summary>
[Hide]
public abstract class PlayerBody : Component
{
	const float Moving = 8, AirTime = 0.12f;

	PlayerController _player;
	SkinnedModelRenderer _body;
	SoldierFigure _figure;
	readonly Dictionary<SkinnedModelRenderer, ModelRenderer.ShadowRenderType> _hidden = [];
	ISoldier _kind;
	/// <summary>Everything has to be found again when the game gets mounted again.</summary>
	object _mounted;
	bool _ready;
	/// <summary>Kept here, as the engine turns the body off before it tells that a player is gone.</summary>
	bool _shown;
	BaseCombatWeapon _weapon;
	GameObject _held;
	Transform _heldPlace;

	internal abstract IWMount Game { get; }
	/// <summary>Who the player should look like now, or null for their own avatar.</summary>
	internal abstract ISoldier Wanted { get; }
	private protected PlayerController Player => _player;
	private protected BaseCombatWeapon Weapon => _weapon;
	private protected virtual string WristBone => "j_wrist_ri";
	/// <summary>Where the player sits, if that's in something of the game.</summary>
	private protected virtual GameObject Seat => null;
	/// <summary>Nobody can see who sits there.</summary>
	private protected virtual bool IsInside => false;
	private protected virtual FigureState State => StateOf( _player, _weapon );
	internal bool IsShown => _ready && _shown && _body.IsValid();

	protected override void OnStart() => _player = GetComponent<PlayerController>();

	protected override void OnUpdate()
	{
		// Only in what the game has seats in, as it has nobody sitting anywhere else
		var seat = Seat;
		if ( !_player.IsValid() || !_player.Renderer.IsValid() || Game is not { IsMounted: true, Moves.Count: > 0 } mount || Wanted is not { } kind || _player.Mode is SitMoveMode && !seat.IsValid() )
		{
			Hide();
			return;
		}
		if ( _mounted != mount.Moves )
		{
			_mounted = mount.Moves;
			_ready = false;
			_kind = null;
		}
		if ( kind.Id != _kind?.Id )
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
		// The games only know how people sit with empty hands
		_weapon = seat.IsValid() ? null : WeaponOf( _player );
		_figure.Take( (_weapon as IHeldGun)?.Info, _weapon is IHeldGun ? null : HoldOf( _weapon ) );
		_shown = true;
		_body.Enabled = !IsInside;
		if ( !_body.Enabled ) return;
		// Our own guns say when they shoot; others are only known to be used by the one who has them
		if ( !IsProxy && _weapon.IsValid() && _weapon is not IHeldGun && Input.Pressed( "attack1" ) ) _figure.Shoot();
		_figure.Update( State );
		Place( seat );
	}

	/// <summary>Sandbox's avatar may get moved down to lie flat, which this one doesn't need.</summary>
	void Place( GameObject seat )
	{
		if ( seat.IsValid() ) _body.WorldTransform = seat.WorldTransform.WithScale( 1 );
		else _body.WorldPosition = _player.WorldPosition;
	}

	internal static BaseCombatWeapon WeaponOf( PlayerController player ) => player.GetComponent<BaseInventoryComponent>()?.ActiveItem as BaseCombatWeapon;

	/// <summary>What a player does right now.</summary>
	internal static FigureState StateOf( PlayerController player, BaseCombatWeapon weapon ) => new()
	{
		Stance = (player.Mode as PlayerMove)?.Stance ?? (player.IsDucking ? Stance.Crouched : Stance.Standing),
		Velocity = player.Velocity,
		Lean = (player.Mode as PlayerMove)?.Lean ?? 0,
		Vault = (player.Mode as PlayerMove)?.Vault,
		Moves = player.Velocity.WithZ( 0 ).Length > Moving && player.WishVelocity.Length > 1,
		Aims = weapon is IHeldGun { IsAimed: true },
		InAir = !player.IsOnGround && player.TimeSinceGrounded > AirTime,
		Climbs = player.Mode is MoveModeLadder,
		Eyes = player.EyeAngles,
		Yaw = player.Renderer.IsValid() ? player.Renderer.WorldRotation.Yaw() : player.EyeAngles.yaw,
		Reload = weapon.IsValid() && weapon.IsReloading ? weapon.ReloadTime : 0,
		ReloadsByRound = weapon.IsValid() && weapon.IncrementalReloading
	};

	async Task Dress( ISoldier kind )
	{
		var model = await PreparedModel.LoadAsync( kind.ModelPath );
		if ( !this.IsValid() || !_player.IsValid() || _kind != kind || !model.IsValid() || model.IsError ) return;
		if ( !_body.IsValid() )
		{
			// Under the avatar, so that everything that hides that from its own player hides this too
			var place = new GameObject( _player.Renderer.GameObject, true, $"{Game.Title} Body" );
			place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_body = place.AddComponent<SkinnedModelRenderer>( false );
			_body.UseAnimGraph = true;
			_figure = new( Game, _body );
		}
		_body.Model = model;
		_figure.Reset();
		_ready = true;
	}

	/// <summary>How to hold what comes from somewhere else.</summary>
	static Hold HoldOf( BaseCombatWeapon weapon )
	{
		var type = weapon.IsValid() ? weapon.HoldType ?? "" : "";
		bool has( params string[] words ) => words.Any( x => type.Contains( x, StringComparison.OrdinalIgnoreCase ) );
		return type == "" || has( "melee", "punch", "none", "item" ) ? Hold.Hands : has( "pistol" ) ? Hold.Pistol : has( "rpg", "shoulder" ) ? Hold.Launcher : Hold.Rifle;
	}

	internal void Shoot() => _figure?.Shoot();
	internal void Strike() => _figure?.Strike();

	protected override void OnPreRender()
	{
		if ( !IsShown ) return;
		Place( Seat );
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
		if ( !_weapon.IsValid() || !_weapon.WorldModel.IsValid() || _figure.Hand is not { } hand ) return;
		if ( _held != _weapon.WorldModel ) (_held, _heldPlace) = (_weapon.WorldModel, _weapon.WorldModel.LocalTransform);
		var place = _weapon is IHeldGun ? hand : hand.ToWorld( _heldPlace );
		// Other weapons aren't made around their grip, but they are right for the avatar's hand. Hold them as far from the wrist as there.
		if ( _weapon is not IHeldGun && _body.TryGetBoneTransform( WristBone, out var wrist ) && _player.Renderer.TryGetBoneTransform( "hand_R", out var theirs ) && _player.Renderer.TryGetBoneTransform( "hold_R", out var hold ) )
			place.Position = wrist.Position - place.Rotation * (hold.ToWorld( _heldPlace ).Rotation.Inverse * (theirs.Position - hold.ToWorld( _heldPlace ).Position));
		_held.WorldTransform = place;
		if ( _held.GetComponent<GunBody>()?.Left is { IsValid: true } other && _figure.LeftHand is { } left ) other.WorldTransform = left;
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

		corpse.Tags.Add( FallenSoldier.PassableTag );
		var body = corpse.GetComponent<SkinnedModelRenderer>();
		// Its joints would be put together from two different bodies if it still had the old ones
		physics.Model = null;
		body.Model = _body.Model;
		body.RenderType = ModelRenderer.ShadowRenderType.On;
		var clip = FallenSoldier.Begin( Game, corpse, _figure, _player.WorldPosition, _player.Renderer.WorldRotation.Yaw() );
		Replay.Falls( _player.GameObject, clip );
		if ( clip is not null ) return;
		physics.Model = _body.Model;
		physics.CopyBonesFrom( _body, true );
		foreach ( var limb in corpse.GetComponentsInChildren<Rigidbody>() ) limb.Velocity = velocity;
	}

	protected override void OnDestroy()
	{
		if ( _body.IsValid() ) _body.GameObject.Destroy();
	}
}
