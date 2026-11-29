using System;
using Sandbox.Npcs.Layers;

namespace Source1;

/// <summary>
/// Animates an armed mounted NPC from its model's sequences: the weapon's full-body activities, the layers a player model plays
/// over its legs, flinch and shot gestures, the aim matrix, and the one-shot actions its behaviour starts.
/// </summary>
[Title( "Source NPC Animator" )]
[Category( "Source 1" )]
[Alias( "Source1.SourceNpcAnimator", "SourceNpcAnimator" )]
public class NpcAnimator : Component, BaseCombatWeapon.IEvents
{
	/// <summary>The model event that fills a magazine during a full-body reload.</summary>
	[Property] public int ReloadEvent { get; set; } = AnimEvents.WeaponReload;

	const string MovementLayer = "movement";
	const string UpperLayer = "upper";
	const string ReloadLayer = "reload";

	static readonly string[] FlinchGestures = ["ACT_GESTURE_FLINCH_HEAD", "ACT_GESTURE_SMALL_FLINCH", "ACT_GESTURE_FLINCH_STOMACH", "ACT_GESTURE_FLINCH_CHEST", "ACT_GESTURE_FLINCH_LEFTARM", "ACT_GESTURE_FLINCH_RIGHTARM"];

	static readonly string[] ActionActivities = ["ACT_FLINCH_HEAD", "ACT_BIG_FLINCH", "ACT_SMALL_FLINCH", "ACT_FLINCH_STOMACH", "ACT_CIT_HEAL", "ACT_COMBINE_THROW_GRENADE", "ACT_COMBINE_AR2_ALTFIRE", "ACT_MELEE_ATTACK1", "ACT_MELEE_ATTACK_SWING", "ACT_METROPOLICE_DEPLOY_MANHACK", "ACT_ACTIVATE_BATON", "ACT_DEACTIVATE_BATON"];

	CombatNpc _npc;
	protected CombatNpc Npc => _npc.IsValid() ? _npc : _npc = GetComponent<CombatNpc>();
	SkinnedModelRenderer Renderer => Npc?.Renderer;

	NpcWeaponLayers _layers;
	(Model, Model, SourceModelWeaponData, string, string) _resolvedFor;
	ModelSequences _sequences;
	LinkAnimation _link;
	NpcTurn _turn;
	(string, bool)[] _choices = [];
	string _aimYawParameter;
	string _aimPitchParameter;
	string _reloadClip;
	string _transition;
	int _shotCount;
	AnimationPlayer _animation;
	bool _shotPending;
	bool _wasReloading;
	int _shownAction;
	int _shownGesture;
	float _aimYaw, _aimPitch;

	/// <summary>The reload clip resolved for the current weapon, used to time the NPC reload. Empty for a looped reload, timed by the weapon.</summary>
	public string Reload => _layers?.Clips.Reload ?? (_layers?.ReloadLoops == true ? null : _reloadClip) ?? "";

	/// <summary>How long reloading <paramref name="rounds"/> takes: the reload clip, or one pass of a looped shotgun insert per round. Null without either.</summary>
	public float? ReloadDuration( int rounds )
	{
		var clips = Renderer?.Model?.AnimationClips();
		if ( clips is null )
			return null;

		if ( clips.TryGetValue( Reload, out var reload ) )
			return reload.Duration;

		var loops = _layers?.ReloadLoops == true;
		return loops && clips.TryGetValue( _reloadClip ?? "", out var insert ) ? insert.Duration * Math.Max( rounds, 1 ) : null;
	}

	/// <summary>True while the behaviour's action clip is the one playing.</summary>
	public bool PlayingAction => Npc?.Action is { } action && _animation?.Current == action;

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !string.Equals( name, WeaponEvents.Attack, StringComparison.OrdinalIgnoreCase ) )
			return;

		_shotPending = true;
	}

	protected override void OnStart()
	{
		if ( IsProxy && Npc.IsValid() )
		{
			_shownAction = Npc.ActionSerial;
			_shownGesture = Npc.GestureSerial;
		}
	}

	protected virtual NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs ) => legs;

	protected virtual string Standing( NpcActivities clips, bool aiming ) => clips.Standing( aiming );

	Model WeaponModel => Npc.Weapon?.WorldModel?.GetComponentInChildren<SkinnedModelRenderer>()?.Model;

	/// <summary>
	/// Resolves the weapon layers once per body model and what the weapon says about how it is held: its model, script and hold.
	/// The HL2 acttable, or a Counter-Strike player model's own layers over its legs.
	/// </summary>
	bool ResolveLayers()
	{
		var model = Renderer.Model;
		var weapon = Npc.Weapon;
		var key = (model, WeaponModel, WeaponSetup.Of( weapon )?.Data, weapon?.HoldType, weapon?.HoldFallback);
		if ( _layers is not null && _resolvedFor == key )
			return false;

		_resolvedFor = key;
		_sequences = ModelSequences.Of( model );
		_link = new LinkAnimation( _sequences );
		var weaponClass = Hl2.ActTable.WeaponClass( _sequences, weapon );
		var acttable = Hl2.ActTable.Resolve( _sequences, weaponClass );
		_layers = ResolveWeaponLayers( model, _sequences, weapon, key.Item2, acttable );
		_reloadClip = _layers.Reloads[0];
		var aim = _layers.Clips.All.Concat( _layers.Upper ).Select( _sequences.Get ).Where( s => s is not null )
			.SelectMany( s => s.AdditiveLayers.Select( _sequences.Get ).Prepend( s ) ).FirstOrDefault( s => s is { BlendAxes.Length: 2 }
				&& s.BlendAxes.Any( a => a.Parameter.EndsWith( "yaw", StringComparison.OrdinalIgnoreCase ) )
				&& s.BlendAxes.Any( a => a.Parameter.EndsWith( "pitch", StringComparison.OrdinalIgnoreCase ) ) );
		_aimYawParameter = aim?.BlendAxes.FirstOrDefault( a => a.Parameter.EndsWith( "yaw", StringComparison.OrdinalIgnoreCase ) )?.Parameter;
		_aimPitchParameter = aim?.BlendAxes.FirstOrDefault( a => a.Parameter.EndsWith( "pitch", StringComparison.OrdinalIgnoreCase ) )?.Parameter;
		return true;
	}

	/// <summary>A locomotion clip's ground speed at its normal rate; for a grid that starts from standing (Source's 9-way blend), its fastest cell's.</summary>
	float GroundSpeed( string clip ) => _sequences?.Get( clip ) is { } sequence
		? sequence.GroundSpeed > 0 ? _animation.GroundSpeed( sequence ) : sequence.BlendGridSpeeds.DefaultIfEmpty().Max()
		: 0;

	/// <summary>A 9-way grid holds a standing cell, so its pose carries the speed: move_x and move_y run from 0 at rest to 1 at full stride.</summary>
	bool ScalesStride( string clip ) => _sequences?.Get( clip ) is { GroundSpeed: <= 0 } sequence
		&& sequence.BlendGridSpeeds.Any( x => x < 1 ) && sequence.BlendGridSpeeds.Any( x => x > 1 );

	/// <summary>Playback rate that makes a locomotion clip's feet match how fast we actually move.</summary>
	static float MoveRate( float ground, float speed, float fallback, bool scalesStride )
	{
		if ( ground <= 1 )
			return Math.Clamp( speed / fallback, 0.5f, 1.5f );

		// Below full stride a 9-way grid slows by its pose, so only faster movement speeds the clip up.
		return Math.Clamp( speed / ground, scalesStride ? 1 : 0.3f, 2.5f );
	}

	void CreatePlayer()
	{
		_animation = new();
		_turn = new NpcTurn( _sequences );
		_animation.EventFired += OnAnimationEvent;
		_animation.UseBlendGrids = true;
		_animation.SynchronizedOverlay = UpperLayer;
		_animation.Gestures = FlinchGestures.Select( _sequences.FindGesture ).Concat( _layers.Shots.SelectMany( x => x ) ).Where( x => x is not null ).Distinct().ToArray();
		_animation.BoneLocks = _layers.Upper.Concat( _layers.Reloads ).Where( x => x is not null ).Distinct()
			.SelectMany( x => _sequences.Get( x ).IkTargets ).Select( t => (t.Bone, t.TargetBone) ).Distinct().ToArray();
		_animation.OverlayLayers = new Dictionary<string, IReadOnlyList<string>>
		{
			[MovementLayer] = _layers.BlendMovement ? [_layers.Clips.Idle, _layers.Clips.AngryIdle, _layers.Clips.AlertIdle] : [],
			[NpcTurn.Layer] = _turn.Gestures,
			[UpperLayer] = _layers.Upper.Where( x => x is not null ).Distinct().ToArray(),
			[ReloadLayer] = _layers.Reloads.Where( x => x is not null ).Distinct().ToArray()
		};
		_choices = [.. _layers.Clips.All.Select( x => (x, true) ), .. ActionActivities.Select( x => (_sequences.FindActivity( x ), false) ), .. _link.Choices, .. _turn.Choices];
		_choices = [.. _choices, .. _sequences.TransitionsTo( _choices.Select( x => x.Item1 ) ).Select( x => (x, false) )];
		_transition = null;
	}

	protected override void OnUpdate()
	{
		var npc = Npc;
		if ( !npc.IsValid() || !Renderer.IsValid() || !Renderer.SceneModel.IsValid() )
			return;

		var weapon = npc.Weapon;
		if ( weapon?.WorldModel.IsValid() == true )
		{
			var weaponRenderer = weapon.WorldModel.GetComponentInChildren<SkinnedModelRenderer>();
			if ( weaponRenderer.IsValid() && weaponRenderer.BoneMergeTarget != Renderer )
			{
				weapon.WorldModel.Parent = Renderer.GameObject;
				weapon.WorldModel.LocalTransform = global::Transform.Zero;
				weaponRenderer.BoneMergeTarget = Renderer;
			}
		}

		if ( ResolveLayers() )
		{
			_animation?.Dispose();
			_animation = null;
		}

		if ( _animation is null )
			CreatePlayer();

		if ( !_animation.Ensure( Renderer, _choices ) )
			return;

		if ( npc.GestureSerial != _shownGesture )
		{
			_shownGesture = npc.GestureSerial;
			_animation.PlayGesture( npc.Gesture );
		}

		UpdatePoseParameters();

		if ( npc.ActionSerial != _shownAction )
		{
			_shownAction = npc.ActionSerial;
			_animation.Play( npc.Action, restart: true );
		}

		var fullBody = PlayingAction && !_animation.Finished;
		if ( !fullBody && _link.Clip( npc.Animation, _animation, out var restart ) is { } linkClip )
		{
			_animation.Play( linkClip, restart: restart );
			fullBody = true;
		}

		if ( fullBody )
		{
			_animation.StopOverlay( MovementLayer );
			_animation.StopOverlay( UpperLayer );
			_animation.StopOverlay( ReloadLayer );
		}
		else
		{
			UpdateLocomotion( npc, weapon );
		}

		_animation.Tick();
		_animation.ApplyBoneLocks( UpperLayer, ReloadLayer );
	}

	void UpdateLocomotion( CombatNpc npc, BaseCombatWeapon weapon )
	{
		var clips = _layers.Clips;
		var reloading = weapon?.IsReloading == true;
		if ( reloading && !_wasReloading && _sequences.Get( Reload )?.Events.Any( Sounds.IsSoundEvent ) != true
			&& Sounds.WeaponSound( weapon, "reload" ) is { } reloadSound )
			Sound.Play( reloadSound, WorldPosition );
		_wasReloading = reloading;

		var aiming = npc.Animation.WeaponStance == AnimationLayer.WeaponStances.Ready;
		var speed = npc.Animation.MoveVelocity.WithZ( 0 ).Length;
		// Run once we are closer to the run clip's ground speed than the walk clip's, as Source picks by speed.
		var walk = clips.Walking( aiming );
		var run = clips.Running( aiming );
		var walkSpeed = GroundSpeed( walk );
		var runSpeed = GroundSpeed( run );
		var running = walkSpeed > 1 && runSpeed > walkSpeed ? speed > (walkSpeed + runSpeed) * 0.5f : speed > ((npc.Movement?.WalkSpeed ?? 0) + (npc.Movement?.RunSpeed ?? 0)) * 0.5f;
		var stance = running ? 2 : speed > 10 ? 1 : 0;
		var gait = running ? run : walk;
		// The stance a reload starts in picks its clip, as CCSPlayerAnimState does.
		if ( !reloading )
			_reloadClip = _layers.Reloads[stance];

		// Moving, already part way through it, or without a full-body reload, the reload stays on the upper body and the legs keep going.
		var upperReload = reloading && _reloadClip is not null && (speed > 10 || clips.Reload is null || _animation.OverlayClip( ReloadLayer ) == _reloadClip);
		var reloadTime = weapon is BulletWeapon { NpcReloadAnimationTime: > 0 } mountedWeapon
			? mountedWeapon.NpcReloadAnimationTime
			: MathF.Max( weapon?.ReloadTime ?? 1, 0.1f );
		if ( upperReload && Renderer.Model.AnimationClips().TryGetValue( _reloadClip, out var gestureClip ) )
			_animation.PlayOverlay( ReloadLayer, _reloadClip, _layers.ReloadLoops ? 1 : gestureClip.Duration / reloadTime, loop: _layers.ReloadLoops );
		else if ( !reloading )
			_animation.StopOverlay( ReloadLayer );

		var shooting = clips.Attack is not null && (_shotPending || _animation.Current == clips.Attack && !_animation.Finished);
		var turn = _turn.Update( npc, _animation, speed <= 10 && (_turn.HasGestures || !reloading && !shooting) );
		var name = reloading && !upperReload && !string.IsNullOrEmpty( Reload ) ? Reload
			: stance > 0 ? gait
			: shooting ? clips.Attack
			: turn ?? Standing( clips, aiming );

		var scalesStride = stance > 0 && ScalesStride( name );
		var ground = running ? runSpeed : walkSpeed;
		if ( stance > 0 && name != gait ) ground = GroundSpeed( name );
		var rate = 1f;
		var blendStride = _layers.BlendMovement && stance > 0 && name == gait && ground > 1 && !scalesStride;
		if ( name == Reload && Renderer.Model.AnimationClips().TryGetValue( Reload ?? "", out var clip ) )
			rate = clip.Duration / reloadTime;
		else if ( blendStride )
			rate = MathF.Max( 1, speed / ground );
		else if ( stance > 0 )
			rate = MoveRate( ground, speed, (running ? npc.Movement?.RunSpeed : npc.Movement?.WalkSpeed) ?? 0, scalesStride );
		// Shorten a companion's stride by blending its standing pose over the moving legs.
		// Directional grids with a standing cell already handle stride through their pose parameters.
		if ( blendStride )
			_animation.PlayOverlay( MovementLayer, Standing( clips, aiming ), loop: true, fade: false, weight: 1 - speed / (ground * rate) );
		else
			_animation.StopOverlay( MovementLayer );

		// Attack and reload clips start with the weapon event that drives them.
		if ( name == clips.Attack || name == Reload )
			_transition = null;
		else if ( _transition is null || _animation.Current != _transition || _animation.Finished )
			_transition = _animation.Current == name ? null : _sequences.Transition( _animation.Current, name );
		if ( _transition is not null )
			_animation.Play( _transition );
		else
			_animation.Play( name, rate, restart: name == clips.Attack && _shotPending );

		// Source's 9-way blend: move_x and move_y are the walk direction in the body's frame, scaled by speed over the grid's full stride.
		var local = WorldRotation.Inverse * npc.Animation.MoveVelocity.WithZ( 0 );
		var stride = speed > 10 && scalesStride ? MathF.Min( 1, speed / ground ) / speed : 0;
		_animation.SetPoseParameter( "move_x", local.x * stride );
		_animation.SetPoseParameter( "move_y", local.y * stride );

		// The weapon pose runs on the legs' cycle, as CCSPlayerAnimState's aim layer does.
		if ( _layers.Upper[stance] is { } upper )
			_animation.PlayOverlay( UpperLayer, upper, loop: true );
		else
			_animation.StopOverlay( UpperLayer );

		var shots = _layers.Shots[stance];
		if ( _shotPending && shots.Length > 0 )
			_animation.PlayGesture( shots[_shotCount++ % shots.Length] );
		_shotPending = false;
	}

	/// <summary>move_yaw follows the walk direction relative to the body, the aim matrix's yaw and pitch the synced look target.</summary>
	void UpdatePoseParameters()
	{
		var npc = Npc;
		_animation.SetMoveYaw( npc.Animation.MoveVelocity, WorldRotation );
		_animation.LookWithHead( npc );

		if ( _aimYawParameter is null )
			return;

		var aiming = npc.Animation.WeaponStance == AnimationLayer.WeaponStances.Ready && npc.Animation.IsLooking && (npc.Action is null || _animation.Current != npc.Action)
			&& npc.Animation.Traversal is null;
		var aim = Rotation.LookAt( npc.Animation.CalculateLookPosition() - npc.EyePosition ).Angles();
		_aimYaw = MathX.Lerp( _aimYaw, aiming ? Angles.NormalizeAngle( aim.yaw - WorldRotation.Yaw() ) : 0, Time.Delta * 8 );
		// Source aim and body pitch are the pitch of the aim direction, positive down like ours (CAI_BaseNPC::SetAim, CBasePlayerAnimState).
		_aimPitch = MathX.Lerp( _aimPitch, aiming ? aim.pitch : 0, Time.Delta * 8 );
		_animation.SetPoseParameter( _aimYawParameter, _aimYaw );
		if ( _aimPitchParameter is not null )
			_animation.SetPoseParameter( _aimPitchParameter, _aimPitch );
	}

	void OnAnimationEvent( SourceModelSequenceData.Event e )
	{
		if ( !Networking.IsHost ) return;

		if ( Npc.Weapon is BulletWeapon { IsReloading: true } weapon && _animation.Current == Reload
			&& (e.Id == ReloadEvent || e.Id is AnimEvents.WeaponReload or AnimEvents.WeaponReloadFillClip) )
			weapon.FillNpcMagazine();

		if ( PlayingAction )
			Npc.OnActionEvent( e );
	}

	protected override void OnDestroy() => _animation?.Dispose();
}
