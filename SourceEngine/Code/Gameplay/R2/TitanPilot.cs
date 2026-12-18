using System;
using Sandbox.Movement;
using Sandbox.Npcs.Layers;

namespace Source1.R2;

/// <summary>
/// A pilot and their titan (titan/sh_titan_embark.gnut, _anim.gnut's FirstPersonSequence, titan_buddy.set).
/// <para>
/// Embarking: holding use (the titan's NPC use prompt shows "Embark BT-7274") within the embark actions' 260 units asks the
/// host, which picks the action as FindBestEmbark does: front, left, right or behind by where the pilot stands (within 0.4
/// of each direction, else the front), the titan's at_mount_stand_* when alert, at_mount_kneel_* at ease
/// (ShouldDoRegularEmbark), and holsters the pilot's weapon (HolsterViewModelAndDisableWeapons). The pilot plays the
/// synced third-person pt_mount_buddy_* (AddEmbarkAnims registers BT's as third person only, so there's no first-person
/// one): its root motion carries them from where it starts, facing the titan, into the chest cockpit at its HIJACK
/// attachment. Everyone else sees that; the pilot's own view rides the clip's camera (its VDU attachment, as
/// thirdPersonCameraAttachments sets), blended in over the sequence's 0.5 seconds and ending seated, looking out of the
/// cockpit. It fades to black over EMBARK_FADE_TIME (0.3 [SP]) before the end and back in on the cockpit
/// (Embark_DelayedFadeOut). The titan's clip plays bt_embark_casual_front and, at play_startup_sound, bt_power_up.
/// </para>
/// <para>
/// Piloting: the player's hull becomes the titan's stand hull (120 x 120 x 235, eyes at 185), stepheight 80, no jumping,
/// 280 walking with no sprint or crouch, reached in speed / acceleration (900) and stopped in speed / deceleration (1500). The
/// titan itself is kept on the pilot by the host, so everyone else sees it walk, turn and fight with its gun; the pilot
/// holds its gun on BT's first-person arms (armsmodel buddypov), and
/// hits on the pilot's hull go to the titan's shield and health. A dash: dodgeSpeed 685 for dodgeDuration 0.3, each
/// taking dodgePowerDrain 50 of 100 power, regained at powerregenrate 12 a second after dodgePowerDelay 0.2, with
/// sound_dodge_1p. Footsteps buddy_jog_* every footstepInterval (700 ms), buddy_sprint_* (415 ms) while dashing.
/// </para>
/// <para>
/// Disembarking: holding use again; the titan plays at_dismount_stand (cockpit opening, bt_sp_player_1p_dismount), the
/// pilot pt_dismount_buddy_stand from the HIJACK attachment, seen first person from ptpov_dismount_buddy_stand's CAMERA
/// (GetDisembarkSequenceForPlayer: teleport, no blend), after ClientCommand_TitanDisembark's 0.2 second fade, and drops out
/// where it ends with their weapon back. A titan that dies with its pilot inside lets them out where it stood.
/// </para>
/// <para>
/// Networking: the host decides who's in which titan and plays the titan's clips (Titan.PilotObject); the pilot's own
/// machine has the say over their state and sequence as over their movement, which every machine plays from the synced
/// properties. The camera, cockpit, fades and prompt exist only on the pilot's machine.
/// </para>
/// </summary>
[Title( "Titanfall 2 Titan Pilot" )]
[Category( "Titanfall 2" )]
public sealed class TitanPilot : Component, Component.IDamageable.IEvents, BaseCombatWeapon.IEvents
{
	public enum States { Pilot, Embarking, Titan, Disembarking }

	const float Hold = 0.5f, EmbarkRange = 260, FadeTime = 0.3f, BlendTime = 0.5f;
	const float DodgeSpeed = 685, DodgeDuration = 0.3f, DodgeDrain = 50, PowerRegen = 12, PowerDelay = 0.2f;
	const float WalkStep = 0.7f, SprintStep = 0.415f, PilotEye = 64;
	const string PilotBody = "models/humans/heroes/mlt_hero_jack.mdl";
	const string PilotArms = "models/weapons/arms/pov_mlt_hero_jack.mdl";
	/// <summary>BT's HIJACK attachment (def_c_spineC) in his own space as he stands: where the pilot sits.</summary>
	static readonly Vector3 Hijack = new( -4, -7, 166 );

	[Sync] public States State { get; private set; }
	internal bool IsPilotFree => State == States.Pilot;
	internal event Action BeforeApplyTitanBody;
	[Sync] public GameObject TitanObject { get; private set; }
	[Sync] public string Sequence { get; private set; }
	[Sync] public float SequenceStart { get; private set; }
	[Sync] public float SequenceLength { get; private set; }
	/// <summary>Where the pilot's clip ends (embarking) or starts (disembarking), facing its start.</summary>
	[Sync] public Transform SequenceAnchor { get; private set; }

	internal PlayerController Player => GetComponent<PlayerController>();
	Titan TitanPart => TitanObject?.GetComponent<Titan>();
	BaseInventoryComponent Inventory => GetComponent<BaseInventoryComponent>();

	// Host.
	BaseInventoryItem _gun, _wasHolding;

	// The pilot's machine.
	TimeSince _useHeld;
	bool _useWasDown;
	bool _faded;
	Transform _from;
	float _power = 100;
	TimeSince _sinceDodge = 10;
	Vector3 _dodge;
	TimeSince _sinceStep;
	bool _abandoned;
	/// <summary>The host: the pilot's own vitals, kept while the player wears the titan's health and shield.</summary>
	(float Health, float MaxHealth, float Armour, float MaxArmour)? _vitals;

	// Every machine.
	GameObject _actor;
	AnimationPlayer _actorAnimation;
	string _actorClip;
	int _actorFrames;
	bool _titanBody;
	bool _shadowsBefore;
	BaseCombatWeapon _heldGun;
	(float Radius, float Height, float EyeTop, float Walk, float Run, float Jump, float Step, bool ThirdPerson, float Accel, float Decel, bool Footsteps, string Duck) _pilot;

	protected override void OnStart()
	{
		// The pilot's body and arms have hundreds of clips each; load them before anyone needs them.
		_ = ModelLoader.LoadAsync( $"mount://r2/{PilotBody}.vmdl" );
		_ = ModelLoader.LoadAsync( $"mount://r2/{PilotArms}.vmdl" );
	}

	// -- Embarking ------------------------------------------------------------------------------------------------------

	/// <summary>The friendly titan within embark range that can be embarked now, if any.</summary>
	Titan Nearby() => Scene.GetAllComponents<Titan>().Where( x => x.Embarkable && x.WorldPosition.Distance( WorldPosition ) <= EmbarkRange )
		.OrderBy( x => x.WorldPosition.DistanceSquared( WorldPosition ) ).FirstOrDefault();

	internal void Embark( Titan titan )
	{
		if ( !IsProxy && State == States.Pilot && titan.IsValid() )
			RequestEmbark( titan.GameObject );
	}

	[Rpc.Host]
	void RequestEmbark( GameObject titanObject )
	{
		var titan = titanObject?.GetComponent<Titan>();
		if ( titan is not { Embarkable: true } || State != States.Pilot || titan.WorldPosition.Distance( WorldPosition ) > EmbarkRange + 64 )
			return;
		// FindBestEmbark: the side the pilot is on, and the pilot facing the titan from there.
		var local = titan.WorldRotation.Inverse * (WorldPosition - titan.WorldPosition).WithZ( 0 ).Normal;
		var (side, facing) = local.x >= 0.4f ? ("front", 180f) : local.y >= 0.4f ? ("left", -90f) : local.y <= -0.4f ? ("right", 90f) : local.x <= -0.4f ? ("behind", 0f) : ("front", 180f);
		var stance = titan.Body?.Animation.WeaponStance == AnimationLayer.WeaponStances.Ready ? "stand" : "kneel";
		titan.PilotObject = GameObject;
		var length = titan.PlayMount( $"at_mount_{stance}_{side}" );
		_wasHolding = Inventory?.ActiveItem;
		Inventory?.Switch( null, allowHolster: true );
		Begin( States.Embarking, titanObject, $"pt_mount_buddy_{stance}_{side}", MathF.Max( length, 1 ),
			new Transform( titan.WorldTransform.PointToWorld( Hijack ), Rotation.FromYaw( titan.WorldRotation.Yaw() + facing ) ) );
	}

	[Rpc.Owner]
	void Begin( States state, GameObject titan, string clip, float length, Transform anchor )
	{
		State = state;
		TitanObject = titan;
		Sequence = clip;
		SequenceStart = Time.Now;
		SequenceLength = length;
		SequenceAnchor = anchor;
		_faded = false;
		_from = Scene.Camera?.WorldTransform ?? Player.EyeTransform;
		Lock( true );
		if ( state == States.Disembarking && Scene.Camera is { } camera )
			ScreenFade.Show( camera, Color.Black, 0.2f, 0.2f );
		MilesPlayer.Play( state == States.Embarking ? "diag_gs_titanBt_embark" : "diag_gs_titanBt_disembark", GameObject, world: false );
	}

	/// <summary>The pilot's machine at the embark's end: they're the titan now, its gun from the host.</summary>
	void BecomeTitan()
	{
		var player = Player;
		if ( TitanPart is { } titan )
		{
			player.WorldPosition = titan.WorldPosition;
			player.EyeAngles = new Angles( 0, titan.WorldRotation.Yaw(), 0 );
		}
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		State = States.Titan;
		ApplyBody();
		Lock( false );
		TakeGun();
	}

	[Rpc.Host]
	void TakeGun()
	{
		if ( TitanPart?.Body is not { } titan || Inventory is not { } inventory )
			return;
		titan.Movement?.Stop();
		if ( titan.Weapon?.GameObject.PrefabInstanceSource is { Length: > 0 } path && GameObject.GetPrefab( path ) is { } prefab )
		{
			_gun = inventory.Pickup( prefab );
			if ( _gun.IsValid() ) inventory.Switch( _gun );
		}
	}

	// -- Disembarking ---------------------------------------------------------------------------------------------------

	[Rpc.Host]
	void RequestDisembark()
	{
		if ( State != States.Titan || TitanPart is not { } titan )
			return;
		GiveBackWeapon();
		var length = titan.PlayMount( "at_dismount_stand" );
		Begin( States.Disembarking, TitanObject, "pt_dismount_buddy_stand", MathF.Max( length, 1 ),
			new Transform( titan.WorldTransform.PointToWorld( Hijack ), Rotation.FromYaw( titan.WorldRotation.Yaw() ) ) );
	}

	void GiveBackWeapon()
	{
		var inventory = Inventory;
		if ( _gun.IsValid() ) inventory?.Remove( _gun );
		if ( _wasHolding.IsValid() ) inventory?.Switch( _wasHolding );
		_gun = _wasHolding = null;
	}

	/// <summary>The pilot's machine at the disembark's end: set down where the clip ends, falling from there.</summary>
	void Landed()
	{
		var player = Player;
		// Where the clip's root motion ends (97 out of the hatch and up), the pilot standing there; never inside the ground.
		var clip = ModelSequences.Of( Model.Load( $"mount://r2/{PilotBody}.vmdl" ) )?.Get( Sequence );
		var feet = SequenceAnchor.PointToWorld( clip?.Movement ?? new Vector3( 97, 0, 20 ) );
		var eye = feet + Vector3.Up * PilotEye;
		RestoreBody();
		var ground = Scene.Trace.Ray( eye, eye + Vector3.Down * 2000 ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( TitanObject ?? GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
		player.WorldPosition = ground.Hit && ground.HitPosition.z > feet.z ? ground.HitPosition : feet;
		player.EyeAngles = new Angles( 0, SequenceAnchor.Rotation.Yaw(), 0 );
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		State = States.Pilot;
		Sequence = null;
		Lock( false );
		Released();
	}

	[Rpc.Host]
	void Released()
	{
		if ( TitanPart is { } titan && titan.PilotObject == GameObject )
			titan.PilotObject = null;
		TitanObject = null;
	}

	/// <summary>The host, when the titan dies or is removed with its pilot inside: out at once where it stood.</summary>
	internal void ForceOut()
	{
		GiveBackWeapon();
		if ( TitanPart is { } titan ) titan.PilotObject = null;
		Out();
	}

	/// <summary>The pilot's machine, its titan gone from under it without word from the host.</summary>
	[Rpc.Host]
	void Abandoned() => ForceOut();

	[Rpc.Owner]
	void Out()
	{
		if ( State == States.Pilot )
			return;
		RestoreBody();
		State = States.Pilot;
		Sequence = null;
		TitanObject = null;
		Lock( false );
	}

	// -- Updates --------------------------------------------------------------------------------------------------------

	protected override void OnUpdate()
	{
		if ( Player is not { } player )
			return;
		UpdatePresence( player );
		UpdateVitals();
		if ( IsProxy )
			return;

		var useDown = Input.Down( player.UseButton );
		if ( useDown && !_useWasDown )
			_useHeld = 0;
		_useWasDown = useDown;
		var held = useDown && _useHeld > Hold;
		var elapsed = Time.Now - SequenceStart;
		if ( State != States.Pilot && !TitanObject.IsValid() && !_abandoned )
		{
			_abandoned = true;
			Abandoned();
			return;
		}
		if ( State == States.Pilot )
			_abandoned = false;

		switch ( State )
		{
			case States.Pilot:
				// PlayerCanEmbarkTitan doesn't need the titan looked at; only not using something else.
				if ( held && (!player.Pressed.IsValid() || player.Pressed.GetComponentInParent<Titan>() is not null) && Nearby() is { } nearby )
					Embark( nearby );
				break;

			case States.Embarking:
				SequenceCamera( "VDU", BlendTime, elapsed );
				if ( !_faded && elapsed >= SequenceLength - FadeTime && Scene.Camera is { } camera )
				{
					_faded = true;
					// Black by the end, held a little past it, then back in on the cockpit.
					ScreenFade.Show( camera, Color.Black, FadeTime + 0.2f, FadeTime, ramp: Time.Delta / FadeTime );
				}
				if ( elapsed >= SequenceLength )
					BecomeTitan();
				break;

			case States.Titan:
				UpdateDodge( player );
				UpdateSteps( player );
				if ( held )
				{
					_useHeld = -100;
					RequestDisembark();
				}
				break;

			case States.Disembarking:
				SequenceCamera( "CAMERA", 0, elapsed );
				if ( elapsed >= SequenceLength )
					Landed();
				break;
		}
	}

	/// <summary>Input and the player's own camera off while a sequence has the view.</summary>
	void Lock( bool locked )
	{
		if ( Player is { } player )
			player.UseInputControls = player.UseLookControls = player.UseCameraControls = !locked;
	}

	/// <summary>The view on the sequence's camera attachment, blended in from where it was over the sequence's blend time.</summary>
	void SequenceCamera( string attachment, float blend, float elapsed )
	{
		// Not before the sequence's model has been posed and animated: until then its camera is in its bind pose.
		if ( _actorFrames < 2 || Scene.Camera is not { } camera || _actor?.GetComponent<SkinnedModelRenderer>()?.GetAttachment( attachment ) is not { } target )
			return;
		var t = blend > 0 ? Math.Clamp( elapsed / blend, 0, 1 ) : 1;
		var s = t * t * (3 - 2 * t);
		camera.WorldPosition = Vector3.Lerp( _from.Position, target.Position, s );
		camera.WorldRotation = Rotation.Slerp( _from.Rotation, target.Rotation, s );
	}

	/// <summary>
	/// Every machine: the pilot's body hidden from embarking until they're out, the titan's hull while they're it, and the
	/// sequence's model playing its clip: the pilot's body for everyone else, and on the pilot's own machine their body
	/// embarking (casting its shadow, its camera the view) and their arms disembarking.
	/// </summary>
	void UpdatePresence( PlayerController player )
	{
		// Left out of the game's view rather than switched off: the body stays whole for anything that reads it (the
		// sandbox player's ragdoll copies its renderer's bones when it dies).
		var hide = State != States.Pilot;
		if ( player.Renderer.IsValid() && player.Renderer.RenderOptions.Game == hide )
		{
			foreach ( var renderer in player.Renderer.GameObject.GetComponentsInChildren<ModelRenderer>( true ) )
				renderer.RenderOptions.Game = !hide;
		}
		// The controller's first person shadow is a copy of the body it draws whatever the body's layers: inside, the pilot
		// casts none (the titan's is the shadow they see).
		if ( !IsProxy && hide && player.CastShadowsInFirstPerson )
		{
			_shadowsBefore = true;
			player.CastShadowsInFirstPerson = false;
		}
		else if ( !hide && _shadowsBefore )
		{
			_shadowsBefore = false;
			player.CastShadowsInFirstPerson = true;
		}

		var titanBody = State is States.Titan or States.Disembarking;
		if ( titanBody && !_titanBody ) ApplyBody();
		else if ( !titanBody && _titanBody ) RestoreBody();

		// The pilot's gun is in the titan's hand: its world model rides the titan's skeleton, so for everyone its muzzle
		// flashes, tracers and sounds come from the titan's gun (whose own is put away meanwhile, see Titan).
		var gun = State == States.Titan ? Inventory?.ActiveItem as BaseCombatWeapon : null;
		var titanRenderer = TitanPart?.Body?.Renderer;
		if ( gun != _heldGun && _heldGun?.WorldModel is { } left && left.GetComponentInChildren<SkinnedModelRenderer>( true ) is { } leftRenderer && player.Renderer.IsValid() )
		{
			left.Parent = player.Renderer.GameObject;
			leftRenderer.BoneMergeTarget = player.Renderer;
		}
		_heldGun = gun;
		if ( gun?.WorldModel is { } world && titanRenderer.IsValid() && world.GetComponentInChildren<SkinnedModelRenderer>( true ) is { } gunRenderer
			&& gunRenderer.BoneMergeTarget != titanRenderer )
		{
			world.Parent = titanRenderer.GameObject;
			world.LocalTransform = global::Transform.Zero;
			gunRenderer.BoneMergeTarget = titanRenderer;
		}
		// Drawn in the titan's hand for everyone else; the pilot, seeing out of the titan, has only the viewmodel.
		if ( !IsProxy && gun?.WorldModel is { } held )
			foreach ( var renderer in held.GetComponentsInChildren<ModelRenderer>( true ) )
				if ( renderer.RenderOptions.Game ) renderer.RenderOptions.Game = false;

		var sequence = State is States.Embarking or States.Disembarking ? Sequence : null;
		var firstPerson = !IsProxy && State == States.Disembarking;
		var clip = sequence is null ? null : firstPerson ? sequence.Replace( "pt_", "ptpov_" ) : sequence;
		if ( clip != _actorClip )
		{
			_actorClip = clip;
			_actorFrames = 0;
			_actorAnimation?.Dispose();
			_actorAnimation = null;
			if ( _actor.IsValid() ) _actor.Destroy();
			if ( clip is null )
				return;
			_actor = new GameObject( false, "titan_pilot_sequence" ) { NetworkMode = NetworkMode.Never };
			var renderer = _actor.AddComponent<SkinnedModelRenderer>();
			renderer.UseAnimGraph = false;
			if ( !IsProxy && !firstPerson ) renderer.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;
			var model = _actor.AddComponent<MountedModel>();
			model.MountName = "r2";
			model.ModelPath = firstPerson ? PilotArms : PilotBody;
			model.Renderer = renderer;
			_actor.Enabled = true;
			_actorAnimation = new AnimationPlayer();
		}
		if ( !_actor.IsValid() || _actor.GetComponent<SkinnedModelRenderer>() is not { Model: { IsError: false } actorModel } actorRenderer )
			return;
		// A retarget (none) skips resolving the sound events of every clip on the model: the pilot's thousands stall for seconds,
		// and the embark clips have none.
		if ( _actorAnimation.Ensure( actorRenderer, [(clip, false)], clip, retarget: ( clip, _ ) => clip ) && _actorAnimation.Current != clip )
			_actorAnimation.Play( clip, restart: true );
		_actorAnimation.Tick();
		_actorFrames++;
		_actor.WorldTransform = SequencePose( ModelSequences.Of( actorModel ).Get( clip ), Time.Now - SequenceStart, actorModel.AnimationClips().TryGetValue( clip, out var c ) ? c.Duration : SequenceLength );
	}

	/// <summary>
	/// The clip's root on its motion: an embark ends at the anchor (the pilot carried into the cockpit from where it starts),
	/// a disembark starts there.
	/// </summary>
	Transform SequencePose( SourceModelSequenceData sequence, float elapsed, float duration )
	{
		var anchor = SequenceAnchor;
		if ( sequence is null )
			return anchor;
		var start = State == States.Embarking ? new Transform( anchor.Position - anchor.Rotation * sequence.Movement, anchor.Rotation ) : anchor;
		var cycle = Math.Clamp( elapsed / MathF.Max( duration, 0.01f ), 0, 1 );
		var (position, yaw) = (sequence.Movement * cycle, 0f);
		if ( sequence.MovementPath is { Length: > 1 } path )
		{
			var at = cycle * (path.Length - 1);
			var index = Math.Min( (int)at, path.Length - 2 );
			position = Vector3.Lerp( path[index], path[index + 1], at - index );
			if ( sequence.MovementYaw is { Length: > 1 } turn )
				yaw = MathX.Lerp( turn[index], turn[index + 1], at - index );
		}
		return start.ToWorld( new Transform( position, Rotation.FromYaw( yaw ) ) );
	}

	/// <summary>The titan's stand hull and movement on the player, kept the same on every machine.</summary>
	void ApplyBody()
	{
		BeforeApplyTitanBody?.Invoke();
		var player = Player;
		var walk = GetComponent<MoveModeWalk>();
		_titanBody = true;
		GameObject.Tags.Add( "titan" );
		// Already titan-sized (the part replaced while inside), the pilot's body it saved stays.
		if ( player.BodyRadius < 60 )
			_pilot = (player.BodyRadius, player.BodyHeight, player.EyeDistanceFromTop, player.WalkSpeed, player.RunSpeed, player.JumpSpeed,
				walk?.StepUpHeight ?? 18, player.ThirdPerson, player.AccelerationTime, player.DeaccelerationTime, player.EnableFootstepSounds, player.DuckButton);
		player.BodyRadius = 60;
		player.BodyHeight = 235;
		player.EyeDistanceFromTop = 235 - 185;
		// A titan neither sprints nor crouches: the sprint key is its dash (UpdateDodge), and ducking is off.
		player.WalkSpeed = 280;
		player.RunSpeed = 280;
		player.DuckButton = null;
		player.IsDucking = false;
		player.JumpSpeed = 0;
		player.AccelerationTime = 280f / 900;
		player.DeaccelerationTime = 280f / 1500;
		player.EnableFootstepSounds = false;
		player.ThirdPerson = false;
		if ( walk.IsValid() ) walk.StepUpHeight = 80;
	}

	void RestoreBody()
	{
		if ( !_titanBody )
			return;
		_titanBody = false;
		GameObject.Tags.Remove( "titan" );
		var player = Player;
		player.BodyRadius = _pilot.Radius;
		player.BodyHeight = _pilot.Height;
		player.EyeDistanceFromTop = _pilot.EyeTop;
		player.WalkSpeed = _pilot.Walk;
		player.RunSpeed = _pilot.Run;
		player.JumpSpeed = _pilot.Jump;
		player.AccelerationTime = _pilot.Accel;
		player.DeaccelerationTime = _pilot.Decel;
		player.EnableFootstepSounds = _pilot.Footsteps;
		player.DuckButton = _pilot.Duck;
		player.ThirdPerson = _pilot.ThirdPerson;
		if ( GetComponent<MoveModeWalk>() is { } walk ) walk.StepUpHeight = _pilot.Step;
	}

	/// <summary>The pilot's shots are the titan's: its shot gesture plays with each, wherever the event is seen.</summary>
	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( State == States.Titan && TitanPart?.GetComponent<TitanAnimator>() is BaseCombatWeapon.IEvents animator )
			animator.OnWeaponEvent( weapon, name );
	}

	/// <summary>
	/// Hits on the pilot's hull while they're the titan land on the titan (its shield, health and doom) instead: the
	/// sandbox player raises this before taking any damage, and drops the hit when it's cancelled.
	/// </summary>
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( e.Victim != GameObject || State != States.Titan || !Networking.IsHost || TitanPart is not { } titan || e.DamageInfo is null )
			return;
		e.Cancelled = true;
		Npcs.HealthOf( titan.GameObject )?.OnDamage( e.DamageInfo );
	}

	/// <summary>A dash along the move input (forward without one), while the power for it is there.</summary>
	void UpdateDodge( PlayerController player )
	{
		if ( _sinceDodge > DodgeDuration + PowerDelay )
			_power = MathF.Min( 100, _power + PowerRegen * Time.Delta );
		if ( Input.Pressed( player.AltMoveButton ) && _power >= DodgeDrain && player.IsOnGround )
		{
			var wish = player.WishVelocity.WithZ( 0 );
			_dodge = (wish.Length > 1 ? wish.Normal : player.EyeAngles.WithPitch( 0 ).Forward) * DodgeSpeed;
			_power -= DodgeDrain;
			_sinceDodge = 0;
			// titan_base.set's sound_dodge_1p, and its _3p for everyone else.
			MilesPlayer.Play( "tone_dash_1p", GameObject, world: false );
			DashSound();
		}
		if ( _sinceDodge < DodgeDuration && player.Body.IsValid() )
			player.Body.Velocity = _dodge.WithZ( player.Body.Velocity.z );
	}

	[Rpc.Broadcast]
	void DashSound()
	{
		if ( IsProxy )
			MilesPlayer.Play( "tone_dash_3p", GameObject, world: true );
	}

	/// <summary>Footsteps every footstepInterval on the ground.</summary>
	void UpdateSteps( PlayerController player )
	{
		var speed = player.Velocity.WithZ( 0 ).Length;
		if ( !player.IsOnGround || speed < 40 )
			return;
		var sprinting = speed > 300;
		if ( _sinceStep < (sprinting ? SprintStep : WalkStep) )
			return;
		_sinceStep = 0;
		var file = System.IO.Path.GetFileNameWithoutExtension( player.GroundSurface?.ResourceName ?? "" ).ToLowerInvariant();
		var surface = file.StartsWith( "r2_" ) ? Uri.UnescapeDataString( file[3..] ) : "default";
		var sound = $"buddy_{(sprinting ? "sprint" : "jog")}_{surface}";
		if ( MilesPlayer.Bank?.HasEvent( sound ) != true )
			sound = $"buddy_{(sprinting ? "sprint" : "jog")}_default";
		MilesPlayer.Play( sound, GameObject, world: false );
	}

	protected override void OnDestroy()
	{
		if ( _titanBody ) GameObject.Tags.Remove( "titan" );
		_actorAnimation?.Dispose();
		if ( _actor.IsValid() ) _actor.Destroy();
	}

	/// <summary>
	/// The host: inside, the player's health and armour are the titan's health and shield, so the HUD shows the titan's;
	/// the pilot's own come back once they're out.
	/// </summary>
	void UpdateVitals()
	{
		if ( !Networking.IsHost || Npcs.HealthOf( GameObject ) is not { } player )
			return;
		if ( State == States.Titan && TitanPart is { Npc: { } npc } titan )
		{
			_vitals ??= (player.Health, player.MaxHealth, player.Armour, player.MaxArmour);
			// Never 0 while inside: the titan's death lets the pilot out with their own health.
			SetVitals( player, MathF.Max( npc.Health, 1 ), npc.MaxHealth, MathF.Max( titan.Shield, 0 ), titan.MaxShield );
		}
		else if ( _vitals is { } pilot )
		{
			SetVitals( player, pilot.Health, pilot.MaxHealth, pilot.Armour, pilot.MaxArmour );
			_vitals = null;
		}
	}

	/// <summary>The maximums only have setters on the player's own type.</summary>
	static void SetVitals( Component.IDamageable target, float health, float maxHealth, float armour, float maxArmour )
	{
		var type = TypeLibrary.GetType( target.GetType() );
		if ( target.MaxHealth != maxHealth ) type?.GetProperty( "MaxHealth" )?.SetValue( target, maxHealth );
		if ( target.MaxArmour != maxArmour ) type?.GetProperty( "MaxArmour" )?.SetValue( target, maxArmour );
		target.Health = health;
		target.Armour = armour;
	}
}
