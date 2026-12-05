using System;

namespace Source1;

/// <summary>Runtime AG2 presentation shared by the mounted weapon definitions.</summary>
[Title( "Source View Model" )]
[Category( "Source 1" )]
[Alias( "Source1.SourceViewModel", "SourceViewModel" )]
public class ViewModel : BaseWeaponModel
{
	/// <summary>The console variable a game sets to draw its own arms, see <see cref="Hands"/>.</summary>
	public const string HandsVariable = "source1_viewmodel_hands";

	/// <summary>
	/// A first-person arms model to draw in place of the gloves Source viewmodels are authored with, such as
	/// weapons/shared/first_person/v_first_person_arms_human.vmdl, or nothing to keep the gloves. It needs the skeleton of the
	/// citizen first-person arms, which the hands are fitted to. Anyone can set it, so it's only used through <see cref="HandsModel"/>.
	/// </summary>
	[ConVar( HandsVariable, Help = "First-person arms model (a .vmdl path) drawn in place of the gloves of mounted Source viewmodels; empty keeps the gloves." )]
	public static string Hands { get; set; } = "";

	/// <summary><see cref="Hands"/> when it's a plain model path in the game's files, otherwise nothing, keeping the gloves.</summary>
	public static string HandsModel => IsModelPath( Hands ) ? Hands : "";

	static bool IsModelPath( string path ) => !string.IsNullOrEmpty( path ) && path.Length <= 256
		&& path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) && !path.Contains( ".." )
		&& path.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' or '.' or '/' );

	/// <summary>Fallback clip names for models whose sequences carry no activities; see <see cref="WeaponClips"/>.</summary>
	[Property] public string Idle { get; set; } = "idle01";
	[Property] public string Draw { get; set; } = "draw";
	[Property] public float DrawPlaybackRate { get; set; } = 1;
	[Property] public string Fire { get; set; } = "fire01";
	[Property] public string AdditionalActivityPrefix { get; set; }
	/// <summary>Weapon family appended to viewmodel activities, such as _SMG in Left 4 Dead.</summary>
	[Property] public string ActivitySuffix { get; set; }
	[Property] public string LastShot { get; set; }
	[Property] public int[] RecoilStages { get; set; } = [1, 2, 3];
	[Property] public bool ResetRecoilOnRelease { get; set; }
	[Property] public float RecoilResetTime { get; set; }
	[Property] public string DryFire { get; set; } = "dryfire";
	[Property] public string Reload { get; set; } = "reload";
	[Property] public string EmptyIdle { get; set; }
	[Property] public float ReloadPlaybackRate { get; set; } = 1;
	[Property] public bool UseEmptyReload { get; set; }
	[Property] public string ReloadInsert { get; set; }
	[Property] public string ReloadEnd { get; set; }
	[Property] public string Pump { get; set; }
	[Property] public string SecondaryFire { get; set; }
	[Property] public string SecondaryWindup { get; set; }
	/// <summary>Reloads shell by shell. A hint for models whose sequences carry no activities; resolved from the model once it loads.</summary>
	[Property] public bool IsIncremental { get; set; }
	[Property] public int? WeaponBodyGroup { get; set; }
	[Property] public string MuzzleAttachment { get; set; }
	[Property] public string ShellAttachment { get; set; }
	[Property] public string CameraBone { get; set; } = "camera";

	/// <summary>Whether this viewmodel takes the <see cref="HandsModel"/> arms, when a game sets one.</summary>
	[Property] public bool ReplaceHands { get; set; } = true;

	/// <summary>Swing the viewmodel around after the look direction with a springy lag. Purely cosmetic.</summary>
	[Property, Group( "Inertia" )] public bool LookInertia { get; set; } = false;

	/// <summary>Spring stiffness: how quickly it pulls back towards the look direction.</summary>
	[Property, Group( "Inertia" ), ShowIf( nameof( LookInertia ), true )] public float LookInertiaFrequency { get; set; } = 3.0f;

	/// <summary>Spring damping: 1 settles with no overshoot, below 1 wobbles before settling.</summary>
	[Property, Group( "Inertia" ), ShowIf( nameof( LookInertia ), true )] public float LookInertiaDamping { get; set; } = 0.35f;

	/// <summary>How far in front of the eye the gun pivots from.</summary>
	[Property, Group( "Inertia" ), ShowIf( nameof( LookInertia ), true )] public float LookInertiaPivotDistance { get; set; } = 10.0f;

	/// <summary>Overall strength of the lag: 0 is off, 1 the spring's natural lag.</summary>
	[Property, Group( "Inertia" ), ShowIf( nameof( LookInertia ), true )] public float LookInertiaAmount { get; set; } = 1.0f;

	Vector2 _lookAngles;
	Vector2 _lookVelocity;
	Vector3 _placementOffset;
	bool _lookInertiaFirstUpdate = true;
	AnimationPlayer _animation;
	WeaponClips _clips;
	WeaponClips _plainClips;
	WeaponClips _deployedClips;
	string _deployClip, _undeployClip, _deployedFire;
	WeaponClips _silencedClips;
	int _alternateShots;
	string _pending;
	BaseCombatWeapon _weapon;
	string BeltClip( string[] clips ) => _weapon is { UsesPrimaryClip: true, Clip1: >= 0 } && _weapon.Clip1 < clips.Length ? clips[_weapon.Clip1] : null;
	string IdleClip => (_weapon as Weapon)?.SelectIdleClip() ?? BeltClip( _clips.BeltIdle ) ?? _weapon switch
	{
		Hl2.GravityWeapon gravity when gravity.HeldObject.IsValid() => _clips.Reload ?? _clips.Idle,
		{ UsesPrimaryClip: true, Clip1: 1 } when _clips.SingleRoundIdle is { } one => one,
		Weapon { UseEmptyIdle: true } or { UsesPrimaryClip: true, Clip1: 0 } => _clips.EmptyIdle ?? _clips.Idle,
		_ => _clips.Idle
	};
	string DrawClip => (_weapon as Weapon)?.SelectDrawClip()
		?? (_clips.EmptyDraw is { } draw && _weapon is (Weapon { UseEmptyIdle: true } or { UsesPrimaryClip: true, Clip1: 0 }) ? draw : _clips.Draw);
	bool _reloading;
	bool _reloadFromEmptyTube;
	(string Start, string Insert, string End) ReloadStages => _reloadFromEmptyTube ? _clips.EmptyTube : (_clips.Reload, _clips.ReloadInsert, _clips.ReloadEnd);
	bool _pumpAfterShot;
	Model _configuredModel;
	string _configuredHands;
	MountedModel _separateHands;
	Model _mirroredModel;
	int[] _eventAttachments = [];
	bool _attachmentsResolved;
	string _reloadFinish;
	(string Name, bool Loop)[] _choices = [];
	static readonly string[] Crouch = ["crouch"];
	// Respawn's clips by their "crouch" activity-modifier variant, chosen as the game does (see ModelSequences.FindActivity).
	readonly Dictionary<string, string> _crouched = [];
	readonly Dictionary<string, string> _crouchedBase = [];
	string _sprintClip, _sprintRaise;
	bool _playingCrouched;
	readonly HashSet<string> _muzzleEventClips = new( StringComparer.OrdinalIgnoreCase );
	bool _hasVentPose;
	int _burstShots;
	TimeSince _lastPrimaryShot = 10;
	GameObject _muzzle;
	GameObject _worldMuzzle;
	readonly Dictionary<GameObject, GameObject> _effectAnchors = new();
	internal event Action<CameraView, float> LensApplied;
	readonly List<(GameObject Anchor, string Type, float Scale, string Particle)> _muzzleFlashes = new();
	readonly List<(string Particle, string Attachment, Vector3? End)> _worldParticles = new();
	bool _scopeHidden;
	string _swingClip;
	string _aimPose;
	const string AimLayer = "aim";
	/// <summary>The clip playing, by its standing name.</summary>
	internal string PlayingClip => Current;
	internal bool IsSwinging => _swingClip is not null && Current == _swingClip;

	SourceModelSequenceData[] _hitSwings = [], _missSwings = [], _primaryAttacks = [], _burstAttacks = [], _silencedAttacks = [];
	string _flashType;
	string _mount;
	SourceGameMount _sourceMount;

	internal virtual bool UsesAdditiveActions => false;
	protected virtual string ActionLayerActivity( string activity ) => null;

	internal virtual SourceModelSequenceData[] ActionVariants( ModelSequences lookup, ModelClips clips, string name )
	{
		if ( lookup.Get( name )?.Activity is not { } activity || ActionLayerActivity( activity ) is not { } layer ) return [];
		return lookup.WithActivity( layer ).Where( sequence => clips.ContainsKey( sequence.Name ) ).ToArray();
	}
	protected virtual IEnumerable<(string Name, bool Loop)> InteractionClips( ModelSequences sequences ) => [];
	protected virtual string IdleInteraction( string current, bool idle, float elapsed ) => null;
	protected virtual bool UsesIdleGrid( SourceModelSequenceData idle ) => false;

	void ConfigureSequences()
	{
		var model = Renderer.Model;
		if ( _configuredModel == model ) return;
		// Held effects can attach before the first animation update. Discard them only when replacing a model.
		if ( _configuredModel is not null )
		{
			foreach ( var anchor in _effectAnchors.Values ) anchor.Destroy();
			_effectAnchors.Clear();
			_muzzleFlashes.Clear();
			_worldParticles.Clear();
		}
		_configuredModel = model;
		if ( WeaponBodyGroup is { } group ) Renderer.SetBodyGroup( "weapons", group );
		_weapon = GetComponentInParent<BaseCombatWeapon>();
		if ( _weapon is BulletWeapon gun ) gun.ApplySilencerBodyGroup( Renderer, gun.Silenced );
		_attachmentsResolved = false;
		// Flashes, tracers and shells are rebuilt from HL2's code; see WeaponEffects.
		MuzzleEffect = null;
		EjectBrass = null;
		TracerEffect = null;
		_mount = MountContent.Of( model );
		_sourceMount = Sandbox.Mounting.Directory.Get( _mount ) as SourceGameMount;
		var lookup = ModelSequences.Of( model );
		var sequences = lookup.All;
		var clips = model.AnimationClips();
		SourceModelSequenceData[] Activities( string activity ) =>
			lookup.WithActivity( activity ).Where( s => !s.Delta && clips.ContainsKey( s.Name ) ).ToArray();
		_hitSwings = _weapon is MeleeWeapon ? Activities( "ACT_VM_HITCENTER" ) : [];
		_missSwings = _weapon is MeleeWeapon ? Activities( "ACT_VM_MISSCENTER" ) : [];
		_flashType = WeaponEffects.FlashType( sequences );
		_plainClips = WeaponClips.Resolve( model, this );
		if ( _weapon is Weapon named ) _plainClips = named.AdjustClips( model, _plainClips );
		if ( _weapon is ProjectileWeapon projectile && _plainClips.Throws )
			_plainClips = projectile.ConfigureThrow( model, _plainClips );
		_primaryAttacks = Activities( "ACT_VM_PRIMARYATTACK" );
		if ( _missSwings.Length > 0 && _hitSwings.Length == 0 )
			_hitSwings = [.. _primaryAttacks, .. Activities( "ACT_VM_SECONDARYATTACK" )];
		_burstAttacks = _plainClips.Burst is null ? [] : Activities( "ACT_VM_SECONDARYATTACK" );
		_silencedClips = _plainClips.AttachSilencer is null ? null : WeaponClips.Resolve( model, this, "_SILENCED" );
		_silencedAttacks = _silencedClips is null ? [] : Activities( "ACT_VM_PRIMARYATTACK_SILENCED" );
		_clips = _plainClips;
		var suffix = (_weapon as Weapon)?.DeployedActivitySuffix ?? "_DEPLOYED";
		_deployedFire = lookup.FindActivity( "ACT_VM_PRIMARYATTACK" + suffix );
		_deployClip = lookup.FindActivity( (_weapon as Weapon)?.DeployActivity ?? "ACT_VM_DEPLOY" );
		_undeployClip = lookup.FindActivity( (_weapon as Weapon)?.UndeployActivity ?? "ACT_VM_UNDEPLOY" );
		_deployedClips = lookup.FindActivity( "ACT_VM_IDLE" + suffix ) is null ? null : WeaponClips.Resolve( model, this, suffix );
		SelectClips();
		if ( _pending == Draw ) _pending = DrawClip;
		IsIncremental = _clips.Incremental;
		_choices = [.. InteractionClips( lookup ), .. Choices( _plainClips ), .. _silencedClips is null ? [] : Choices( _silencedClips ),
			.. _deployedClips is null ? [] : Choices( _deployedClips ), (_deployClip, false), (_undeployClip, false), (_deployedFire, false),
			.. _hitSwings.Concat( _missSwings ).Concat( _primaryAttacks ).Concat( _burstAttacks ).Concat( _silencedAttacks ).Select( s => (s.Name, false) )];
		if ( AdditionalActivityPrefix is { Length: > 0 } prefix )
			_choices = [.. _choices, .. sequences.Where( s => !s.Delta && s.Activity?.StartsWith( prefix, StringComparison.Ordinal ) == true )
				.Select( s => (s.Name, s.Looping) )];
		if ( _weapon is ProjectileWeapon { Kind: Projectile.Kinds.Rocket } )
			_choices = [.. _choices, (_clips.LoweredIdle, true), (_clips.Lower, false), (_clips.Raise, false)];
		if ( _weapon is Weapon mounted ) _choices = [.. mounted.AdditionalViewSequences, (mounted.HolsterSequence, false), .. _choices];
		_muzzleEventClips.Clear();
		foreach ( var sequence in sequences )
			if ( sequence.Events.Any( AnimEvents.IsMuzzleFlash ) ) _muzzleEventClips.Add( sequence.Name );
		_hasVentPose = model.GetData<SourceModelPoseLayerData[]>()?.Any( p => p.Parameter == "VentPoses" ) == true;
		_crouched.Clear();
		_crouchedBase.Clear();
		foreach ( var (name, _) in _choices )
			if ( lookup.Get( name ) is { Activity.Length: > 0 } sequence
				&& lookup.FindActivity( sequence.Activity, Crouch, sequence.Delta ) is { } variant && variant != name
				&& lookup.Get( variant ).ActivityModifiers.Contains( "crouch", StringComparer.OrdinalIgnoreCase ) )
			{
				_crouched[name] = variant;
				_crouchedBase.TryAdd( variant, name );
			}
		_sprintClip = lookup.FindActivity( "ACT_VM_SPRINT" );
		_sprintRaise = lookup.FindActivity( "ACT_VM_RAISE_FROM_SPRINT" );
		_choices = [.. _choices, .. _crouched.Values.Distinct().Select( name => (name, lookup.Get( name )?.Looping == true) ), (_sprintClip, true), (_sprintRaise, false)];
		_animation?.Dispose();
		var deltaBase = lookup.FindActivity( "ACT_VM_ADS_IN" );
		// Titanfall's viewmodels blend their idles and shots by ads_blend and their draws and reloads' run_layer by velocity.
		_animation = new() { DeltaBase = deltaBase, DeltaBaseCrouch = lookup.FindActivity( "ACT_VM_ADS_IN", Crouch ), UseBlendGrids = deltaBase is not null || UsesIdleGrid( lookup.Get( _clips.Idle ) ), UseDeltaGrids = deltaBase is not null };
		foreach ( var (name, _) in _choices )
			if ( lookup.Get( name ) is { Delta: true } shot && (UsesAdditiveActions && name != _clips.Idle || name == _clips.LastShot || name == _clips.LastShotLeft || name == _clips.SingleRoundIdle) )
				_animation.ActionLayers[name] = [shot];
			else if ( ActionVariants( lookup, clips, name ) is { Length: > 0 } variants )
				_animation.ActionLayers[name] = variants;
		_animation.ActionBase = _clips.Idle;
		_aimPose = (_weapon as Weapon)?.AimPoseClip( model );
		if ( _aimPose is not null ) _animation.OverlayLayers = new Dictionary<string, IReadOnlyList<string>> { [AimLayer] = [_aimPose] };
		_animation.EventFired += OnSequenceEvent;
		Renderer.RenderOptions.Overlay = true;
		UpdateHands();
	}

	static (string Name, bool Loop)[] Choices( WeaponClips clips ) => [(clips.Idle, true), (clips.EmptyIdle, true), (clips.Draw, false), (clips.EmptyDraw, false), (clips.Fire, false),
		(clips.SecondaryFire, false), (clips.DryFire, false), (clips.LastShot, false), (clips.LastShotLeft, false), (clips.SingleRoundIdle, true), (clips.Reload, false), (clips.EmptyReload, false), (clips.ReloadInsert, false),
		(clips.ReloadEnd, false), (clips.Pump, false), (clips.Bolt, false), (clips.ThrowWindup, false), (clips.LowWindup, false), (clips.Lob.Clip, false), (clips.SecondaryWindup, false),
		(clips.EmptyTube.Start, false), (clips.EmptyTube.Insert, false), (clips.EmptyTube.End, false), (clips.EmptyTubeReady, false),
		(clips.AttachSilencer, false), (clips.DetachSilencer, false), .. clips.BeltIdle.Select( name => (name, true) ), .. clips.BeltFire.Select( name => (name, false) ), .. clips.Recoil.Select( name => (name, false) )];

	/// <summary>Silenced weapons play their *_SILENCED clips.</summary>
	void SelectClips() => _clips = _weapon switch
	{
		Weapon { UsesDeployedClips: true } => _deployedClips ?? _plainClips,
		BulletWeapon { Silenced: true } => _silencedClips ?? _plainClips,
		_ => _plainClips
	};

	internal void OnDeployChanged( bool deployed )
	{
		if ( _deployedClips is null ) return;
		_clips = deployed ? _deployedClips : _plainClips;
		ResetBurst();
		Play( (deployed ? _deployClip : _undeployClip) ?? IdleClip );
	}

	void OnSequenceEvent( SourceModelSequenceData.Event e )
	{
		(_weapon as Weapon)?.OnViewModelSequenceEvent( this, e );
		if ( e.Name == "AE_MUZZLEFLASH" )
		{
			// The event takes a weapon type and attachment name, or a one-based muzzle index.
			var attachment = e.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ).ElementAtOrDefault( 1 );
			MuzzleFlash( attachment is null ? EventAttachment( e.Options ) : Renderer.GetAttachmentObject( attachment ), WeaponEffects.FlashType( e.Options ) );
		}
		// CL_EVENT_MUZZLEFLASH0-3 imply attachments 1-4. Counter-Strike's option numbers its attachment instead.
		else if ( AnimEvents.IsMuzzleFlash( e.Id ) )
			MuzzleFlash( EventAttachment( e.Options ) ?? AttachmentObject( (e.Id - AnimEvents.MuzzleFlash0) / 10 ), null );
		else if ( AnimEvents.FollowMuzzleParticle( e ) is { } muzzle )
			MuzzleFlash( Renderer.GetAttachmentObject( muzzle.Attachment ), null, muzzle.Name );
		else if ( AnimEvents.FollowParticle( e ) is { } particle && Renderer.GetAttachmentObject( particle.Attachment ) is { IsValid: true } target )
			MountedEffects.Attach( particle.Name, EffectAnchor( target ), _mount );
		else if ( _sourceMount?.ReadBrassEvent( e ) is { } brass )
			EjectShell( brass, EventAttachment( brass.Attachment ) ?? NamedAttachment( brass.Attachment ) );
		else if ( e.Name == "AE_WPN_EJECTMAG" )
			EjectMagazine();
		// CL_EVENT_EJECTBRASS1 always uses attachment 2; its option is the shell type.
		else if ( e.Id == AnimEvents.EjectBrass1 )
			EjectShell( new( WeaponEffects.ShellModel( int.TryParse( e.Options, out var shell ) ? shell : 0 ), null ), AttachmentObject( 1 ) );
		else if ( _weapon is Weapon weapon && weapon.BrassForEvent( e ) is { } casing )
			EjectShell( new( casing, null ), AttachmentObject( 1 ) );
	}

	/// <summary>Titanfall's events name their attachment.</summary>
	GameObject NamedAttachment( string name ) => name is not null && Renderer.Model.Attachments.All.Any( a => a.Name == name ) ? Renderer.GetAttachmentObject( name ) : null;

	/// <summary>An event's attachment by its 1-based number, as Source's GetAttachment( int ) reads it.</summary>
	GameObject EventAttachment( string option )
	{
		if ( !int.TryParse( option?.Trim(), out var number ) || number < 1 || number > Renderer.Model.Attachments.All.Count ) return null;
		var index = number - 1;
		return AttachmentObject( index < _eventAttachments.Length ? _eventAttachments[index] : index );
	}

	/// <summary>
	/// GMod's c_ copies of Counter-Strike's left-handed viewmodels mirror the geometry and animation but keep
	/// the authored attachment numbers, so an event names the mirror twin of the gun that fires (the dual
	/// Elites' other pistol). Map each attachment to the one at its mirrored bind-pose position, where there is one.
	/// </summary>
	static int[] MirrorTwins( Model model )
	{
		var attachments = model.Attachments.All;
		var positions = attachments.Select( a => a.WorldTransform.Position ).ToArray();
		return [.. positions.Select( ( position, index ) =>
		{
			var mirrored = position.WithY( -position.y );
			var twin = Enumerable.Range( 0, positions.Length ).Where( other => other != index ).OrderBy( other => positions[other].Distance( mirrored ) ).FirstOrDefault( -1 );
			return twin >= 0 && positions[twin].Distance( mirrored ) < 1 ? twin : index;
		} )];
	}

	GameObject AttachmentObject( int index )
	{
		var attachments = Renderer.Model.Attachments.All;
		return index >= 0 && index < attachments.Count ? Renderer.GetAttachmentObject( attachments[index] ) : null;
	}

	/// <summary>The muzzle where the world camera shows it, for tracers and projectiles.</summary>
	public Vector3 WorldMuzzlePosition => _muzzle.IsValid() ? DrawnPosition( _muzzle ) : GameObject.WorldPosition;

	/// <summary>Horizontal field of view at a 4:3 aspect ratio.</summary>
	internal const float DefaultFieldOfView = 54;

	[Property] public float FieldOfView { get; set; } = DefaultFieldOfView;

	/// <summary>How far a Titanfall gun is aimed down its sights: its idles and shots play over ACT_VM_ADS_IN at this point.</summary>
	public float AdsFraction { get; set; }

	/// <summary>The holder's ground speed, Titanfall's viewmodel "velocity" pose parameter (its run_layer runs 0 to 173).</summary>
	public float MoveSpeed { get; set; }

	/// <summary>
	/// How crouched a Titanfall gun's holder is: its delta clips play over the crouched ACT_VM_ADS_IN by this much, and past
	/// halfway every clip plays its "crouch" variant.
	/// </summary>
	public float CrouchFraction { get; set; }

	/// <summary>The holder sprints with the gun down: ACT_VM_SPRINT loops in place of the idle, ACT_VM_RAISE_FROM_SPRINT ends it.</summary>
	public bool Sprinting { get; set; }

	/// <summary>Seconds per sprint cycle (Titanfall's sprintcycle_time); zero plays the clip at its own rate.</summary>
	public float SprintCycleTime { get; set; }

	bool Crouched => CrouchFraction >= 0.5f;
	string Stance( string clip ) => clip is not null && Crouched && _crouched.TryGetValue( clip, out var variant ) ? variant : clip;
	/// <summary>The playing clip by its standing name, a crouch variant mapped back, so checks against the clip set hold crouched too.</summary>
	string Current => _animation?.Current is { } clip && _crouchedBase.TryGetValue( clip, out var standing ) ? standing : _animation?.Current;
	internal bool IsPlayingActivity( string activity ) => _animation is { Finished: false } && Renderer?.Model is { } model
		&& ModelSequences.Of( model ).Get( Current )?.Activity == activity;
	bool IsIdle( string clip ) => clip is not null && (clip == IdleClip || clip == Stance( IdleClip ));
	[Property] public string WeaponClass { get; set; }
	[Property] public Vector3 PositionOffset { get; set; }

	/// <summary>
	/// Source draws viewmodels through their own fixed lens. Stretching the viewmodel across the view by the ratio of the
	/// world camera's lens to that one puts every point where the fixed lens would draw it, without a second camera.
	/// </summary>
	internal void ApplyLens( CameraComponent camera, in CameraView view, float fovOffset )
	{
		var rect = camera.ScreenRect;
		var aspect = rect.Height > 0 ? rect.Width / rect.Height : Screen.Aspect;
		var tangent = MathF.Tan( view.FieldOfView.DegreeToRadian() * 0.5f );
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal ) tangent /= aspect;
		var lens = MathF.Tan( (Math.Clamp( FieldOfView - fovOffset, 0.1f, 179f ) * 0.5f).DegreeToRadian() ) * 0.75f;
		var stretch = tangent / lens;
		WorldScale = new Vector3( 1, stretch, stretch );
		// The viewmodel lens projects translations from the eye as well as the mesh itself.
		var fromEye = view.Rotation.Inverse * _placementOffset;
		WorldPosition += view.Rotation * (fromEye * WorldScale - fromEye);
		UpdateWorldMuzzle();
		foreach ( var (attachment, anchor) in _effectAnchors )
			PlaceEffectAnchor( attachment, anchor );
		foreach ( var flash in _muzzleFlashes )
			WeaponEffects.MuzzleFlash( flash.Type, flash.Anchor, true, _mount, flash.Scale, flash.Particle );
		_muzzleFlashes.Clear();
		FlushWorldParticles();
		LensApplied?.Invoke( view, stretch );
	}

	internal bool TryFinishShotEffects()
	{
		if ( _animation?.HasPendingEvent( "AE_CL_CREATE_PARTICLE_BRASS" ) == true ) return false;
		FlushWorldParticles();
		return true;
	}

	void FlushWorldParticles()
	{
		foreach ( var (particle, attachment, end) in _worldParticles )
		{
			var pose = attachment is null ? null : Renderer.GetAttachment( attachment );
			if ( end.HasValue )
				MountedEffects.Spawn( particle, new Transform( pose.HasValue ? DrawnPoint( pose.Value.Position ) : GetTracerOrigin().Position ), _mount, end );
			else if ( pose is { } port )
				MountedEffects.Spawn( particle, new Transform( DrawnPoint( port.Position ), port.Rotation ), _mount );
		}
		_worldParticles.Clear();
	}

	internal void QueueParticle( string particle, string attachment, Vector3? end = null ) => _worldParticles.Add( (particle, attachment, end) );

	/// <summary>
	/// The muzzle where the world camera shows it, outside the stretched viewmodel so effects parented to it keep their
	/// own proportions.
	/// </summary>
	void UpdateWorldMuzzle()
	{
		if ( !_muzzle.IsValid() ) return;
		if ( !_worldMuzzle.IsValid() )
		{
			_worldMuzzle = new GameObject( GameObject.Parent, true, "Mounted viewmodel world muzzle" );
			_worldMuzzle.NetworkMode = NetworkMode.Never;
			_worldMuzzle.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}
		_worldMuzzle.WorldTransform = new Transform( DrawnPosition( _muzzle ), _muzzle.WorldRotation );
		MuzzleGameObject = _worldMuzzle;
	}

	internal GameObject EffectAnchor( GameObject attachment )
	{
		if ( _effectAnchors.TryGetValue( attachment, out var anchor ) ) return anchor;

		anchor = new GameObject( GameObject, true, "Viewmodel effect attachment" );
		anchor.NetworkMode = NetworkMode.Never;
		_effectAnchors.Add( attachment, anchor );
		PlaceEffectAnchor( attachment, anchor );
		return anchor;
	}

	void PlaceEffectAnchor( GameObject attachment, GameObject anchor )
	{
		if ( !attachment.IsValid() ) return;
		anchor.WorldPosition = DrawnPosition( attachment );
		anchor.WorldScale = Vector3.One;
		if ( !Mirrored ) anchor.WorldRotation = attachment.WorldRotation;
	}

	void MuzzleFlash( GameObject attachment, string type, string particle = null )
	{
		var weapon = _weapon as Weapon;
		particle ??= weapon?.MuzzleFlashParticle;
		// Non-bullet weapons have muzzle flashes only when their sequence authors a particle.
		if ( !weapon.IsValid() || (weapon is not BulletWeapon && particle is null)
			|| weapon is BulletWeapon { Silenced: true } || GameObject.Tags.Has( "sniper_scoped" ) ) return;
		if ( weapon.ViewMuzzleAttachment is { } port ) attachment = Renderer.GetAttachmentObject( port ) ?? attachment;
		attachment ??= _muzzle;
		type ??= _flashType ?? weapon.Setup.FlashType;
		if ( !attachment.IsValid() ) return;
		attachment = EffectAnchor( attachment );
		_muzzleFlashes.Add( (attachment, type, weapon.Setup.FlashScale, particle) );
	}

	/// <summary>
	/// Like Source's FormatViewModelAttachment, world brass starts where the viewmodel draws the port; that only
	/// moves the origin, so the port's axes are used as posed. A mirrored model reflects them with its bones.
	/// </summary>
	void EjectShell( ShellEjection shell, GameObject attachment )
	{
		if ( !attachment.IsValid() || !Scene.Camera.IsValid() ) return;
		var owner = _weapon?.Owner;
		shell.Eject( attachment, Scene.Camera.WorldRotation, owner.IsValid() ? owner.Velocity : Vector3.Zero, _mount, this );
	}

	void EjectMagazine()
	{
		if ( _weapon is not Weapon { Setup.Data: { MagazineModel: { } model } script } weapon ) return;
		if ( Renderer.GetAttachmentObject( "mag_point" ) is not { IsValid: true } port ) return;

		var facing = Rotation.LookAt( weapon.AimRay.Forward );
		var force = script.MagazineEjectForce;
		var velocity = facing.Forward * force.x + facing.Right * force.y + facing.Up * force.z;
		if ( weapon.Owner is { IsValid: true } owner ) velocity += owner.Velocity * 0.25f;
		var position = DrawnPosition( port );
		var exit = Scene.Trace.Ray( weapon.AimRay.Position, position ).Size( Vector3.One * 6 )
			.IgnoreGameObjectHierarchy( weapon.AimIgnoreRoot ).WithTag( "world" ).Run();
		if ( exit.Hit ) position = exit.EndPosition;
		WeaponEffects.SpawnShell( model, position, port.WorldRotation, velocity, Angles.Zero, _mount,
			lifetime: 20, bounce: null, casing: false, viewModelLayer: true );
	}

	void Play( string name, bool redraw = false, bool restart = true, bool blend = false, string finishEvent = null, bool continueAction = false )
	{
		// The checks go by the clip's standing name; only the clip played is its crouch variant.
		var played = Stance( name );
		_pending = name;
		_animation ??= new();
		if ( !_animation.IsReady || string.IsNullOrEmpty( played ) ) return;
		var rate = !redraw && !_reloading && (name == _clips.Draw || name == _clips.EmptyDraw) ? DrawPlaybackRate : 1f;
		var weapon = _weapon;
		// The weapon times shell insertion. Its independently authored action layer plays at its own rate.
		if ( _reloading && weapon.IsValid() && !_animation.ActionLayers.ContainsKey( played ) && Renderer.Model.AnimationClips().TryGetValue( played, out var clip ) )
		{
			if ( name == _clips.Reload && weapon is BulletWeapon { AutomaticPump: false } && ReloadPlaybackRate > 0 )
				rate = ReloadPlaybackRate;
			else
			{
				var opening = name == ReloadStages.Start || (name == _clips.EmptyReload && weapon is Weapon { TimesEmptyReloadAsOpening: true });
				var duration = opening && _clips.Incremental ? weapon.ReloadStartTime : weapon.ReloadTime;
				rate = duration > 0 ? clip.Duration / duration : 1;
			}
		}
		if ( name == _sprintClip && SprintCycleTime > 0 && Renderer.Model.AnimationClips().TryGetValue( played, out var sprint ) )
			rate = sprint.Duration / SprintCycleTime;
		if ( name == ReloadStages.End && ReloadPlaybackRate > 0 ) rate = ReloadPlaybackRate;
		_animation.Play( played, rate * ((_weapon as Weapon)?.ThrowClipRate( name ) ?? 1), restart, blend, finishEvent, continueAction );
		if ( name == _clips.Pump && (weapon is Weapon pumped ? pumped.PumpSoundRole : "special1") is { } pumpSound ) Sounds.PlayWeaponSound( weapon, pumpSound );
		_pending = null;
	}

	/// <summary>Resolved once per model, after the renderer has built its attachment objects.</summary>
	void ResolveAttachments()
	{
		if ( _attachmentsResolved ) return;
		_attachmentsResolved = true;
		// Source's default muzzle is attachment 1; muzzle events may name another.
		_muzzle = MuzzleAttachment is null ? (NamedAttachment( "muzzle_flash" ) ?? AttachmentObject( 0 )) : Renderer.GetAttachmentObject( MuzzleAttachment );
		ShellEjectGameObject = ShellAttachment is null ? (NamedAttachment( "shell" ) ?? AttachmentObject( 1 )) : Renderer.GetAttachmentObject( ShellAttachment );
	}

	/// <summary>The only entry point for the replacement hands; they configure themselves whenever the model changes.</summary>
	void UpdateHands()
	{
		_configuredHands = ReplaceHands ? Hands : null;
		// Arms set or cleared switch between the handless model and the gloved fallback.
		if ( GetComponentInChildren<MountedModel>() is { } mounted && Renderer?.Model is { } loaded && loaded.ResourcePath != mounted.ResourcePath )
			mounted.ChangeModel( mounted.ModelPath );
		if ( ReplaceHands && HandsModel.Length > 0 )
			GetOrAddComponent<ViewModelHands>().Source = Renderer;
	}

	// Games with c_hands author the weapon and arms on the same skeleton.
	void UpdateSeparateHands( string path, bool visible )
	{
		if ( _separateHands.IsValid() )
		{
			if ( !string.IsNullOrEmpty( path ) && _separateHands.Renderer.BoneMergeTarget == Renderer )
			{
				if ( _separateHands.ModelPath != path ) _separateHands.ChangeModel( path, keepVisible: true );
				return;
			}
			_separateHands.GameObject.Destroy();
			_separateHands = null;
		}
		if ( string.IsNullOrEmpty( path ) ) return;

		var go = new GameObject( Renderer.GameObject, false, "Mounted first-person hands" );
		go.NetworkMode = NetworkMode.Never;
		var arms = go.AddComponent<SkinnedModelRenderer>();
		arms.UseAnimGraph = false;
		arms.BoneMergeTarget = Renderer;
		arms.RenderType = ModelRenderer.ShadowRenderType.Off;
		arms.RenderOptions.Game = visible && Renderer.RenderOptions.Game;
		arms.RenderOptions.Overlay = visible && Renderer.RenderOptions.Overlay;

		_separateHands = go.AddComponent<MountedModel>();
		_separateHands.MountName = _mount;
		_separateHands.ModelPath = path;
		_separateHands.Renderer = arms;
		go.Enabled = true;
	}

	string LauncherIdleTransition()
	{
		if ( _clips.LoweredIdle is null || _weapon is not ProjectileWeapon { Kind: Projectile.Kinds.Rocket, ShouldPlayIdle: true } launcher ) return null;
		var current = Current;
		if ( current is null ) return null;
		if ( !launcher.HasPrimaryAmmo() && !launcher.LiveRocket.IsValid() )
		{
			if ( current == _clips.Idle ) return _clips.Lower ?? _clips.LoweredIdle;
			if ( current == _clips.Fire || (current == _clips.Lower && _animation.InFadeOut) ) return _clips.LoweredIdle;
		}
		else if ( current == _clips.LoweredIdle || (current == _clips.Lower && _animation.InFadeOut) )
			return _clips.Raise ?? _clips.Idle;

		if ( current == _clips.Raise && _animation.InFadeOut ) return _clips.Idle;
		return null;
	}

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || !Renderer.SceneModel.IsValid() ) return;
		ConfigureSequences();
		UpdateMirror();
		var data = WeaponSetup.Of( _weapon )?.Data;
		if ( _configuredHands != (ReplaceHands ? Hands : null) ) UpdateHands();
		var hands = GetComponent<ViewModelHands>();
		var replacing = ReplaceHands && HandsModel.Length > 0;
		if ( replacing && hands.IsValid() && !hands.Prepare( !string.IsNullOrEmpty( data?.SeparateHandsModel ) ) ) return;
		var retiring = !replacing && hands.IsValid();
		UpdateSeparateHands( replacing && hands?.HasReplacement == true ? null : data?.HandsFor( _weapon.Holder?.Renderer?.Model ), !retiring );
		if ( retiring && (!_separateHands.IsValid() || _separateHands.Renderer.SceneModel.IsValid() && _separateHands.Renderer.Enabled) )
		{
			// Keep animating the current pair until the survivor mesh can take its place.
			hands.Destroy();
			hands = null;
			if ( _separateHands.IsValid() )
			{
				_separateHands.Renderer.RenderOptions.Game = Renderer.RenderOptions.Game;
				_separateHands.Renderer.RenderOptions.Overlay = Renderer.RenderOptions.Overlay;
			}
		}
		var ready = _animation.IsReady || _animation.Ensure( Renderer, _choices, Stance( _pending ?? IdleClip ) );
		_animation.HideWhilePreparing( GameObject );
		if ( !ready ) return;
		_animation.SetLayerWeight( AnimationPlayer.DeltaBaseLayer, AdsFraction );
		_animation.SetLayerWeight( AnimationPlayer.DeltaBaseCrouchLayer, CrouchFraction );
		_animation.SetPoseParameter( "ads_blend", AdsFraction );
		_animation.SetPoseParameter( "velocity", MoveSpeed );
		if ( _aimPose is not null ) _animation.PlayOverlay( AimLayer, _aimPose, loop: true, fade: false, weight: AdsFraction );
		if ( ResetRecoilOnRelease && !Input.Down( "attack1" ) ) _burstShots = 0;
		ResolveAttachments();
		UpdateScopeVisibility();
		if ( _pending is not null ) Play( _pending, restart: false );
		else if ( !_reloading && _sprintClip is not null && Sprinting && IsIdle( Current ) ) Play( _sprintClip );
		else if ( _sprintClip is not null && !Sprinting && Current == _sprintClip ) Play( _sprintRaise ?? IdleClip );
		else if ( _playingCrouched != Crouched && IsIdle( Current ) )
		{
			_playingCrouched = Crouched;
			Play( IdleClip, restart: false );
		}
		else if ( _reloading && _weapon is BulletWeapon { AutomaticPump: false }
			&& _clips.ReloadInsert is { } firstInsert && Current == _clips.Reload && _animation.Finished )
			Play( firstInsert );
		else if ( _reloadFinish is not null && _animation.Finished )
		{
			var finish = _reloadFinish;
			_reloadFinish = null;
			_reloading = false;
			Play( finish );
		}
		else if ( _clips.Lob.Clip is not null && (Current == _clips.Lob.Clip || Current == _clips.Roll.Clip) )
		{
			var release = Current == _clips.Lob.Clip ? _clips.Lob : _clips.Roll;
			if ( _animation.Elapsed >= release.Delay + Hl2.Grenade.RethrowDelay )
				Play( _weapon.HasPrimaryAmmo() ? _clips.Draw : _clips.Idle, redraw: true );
		}
		else if ( !_reloading && LauncherIdleTransition() is { } transition ) Play( transition );
		// Bugbait redraws at normal speed but schedules idle using its deploy time.
		else if ( _weapon is ProjectileWeapon { Kind: Projectile.Kinds.Bugbait } bait && Current == _clips.Draw && _animation.Elapsed >= bait.DeployTime )
			Play( IdleClip );
		else if ( !_reloading && IdleInteraction( Current, IsIdle( Current ), _animation.Elapsed ) is { } interaction )
		{
			if ( Current != interaction ) Play( interaction );
		}
		// The empty draw holds its last frame until the original sequence duration elapses.
		else if ( !_reloading && _animation.Finished && (Current != _clips.EmptyDraw || _animation.Elapsed >= _animation.Duration)
			&& !IsIdle( Current ) && Current != _sprintClip && Current != _clips.LoweredIdle && Current != _clips.ThrowWindup && Current != _clips.LowWindup )
		{
			if ( _clips.Throws && Current == _clips.Fire )
			{
				// Magazine-fed throws redraw through the authoritative reload. Starting
				// Draw here as well would restart it on the following physics tick.
				var weapon = _weapon;
				if ( !weapon.IsValid() || !weapon.UsesPrimaryClip )
				{
					var empty = weapon.IsValid() && !weapon.HasPrimaryAmmo();
					// Keep the spent item out of view until the inventory switches weapons.
					if ( !empty || weapon is not ProjectileWeapon { ThrowRecovery: not null } )
						Play( empty ? _clips.Idle : _clips.Draw, redraw: true );
				}
			}
			else if ( _pumpAfterShot && !string.IsNullOrEmpty( _clips.Pump ) )
				PlayPump();
			else if ( _weapon is not Source1.Weapon { ShouldPlayIdle: false } )
				Play( IdleClip );
		}
		_animation.Tick();
		hands?.Animate( _animation, _choices );
		// The pulse rifle samples its shot count before the next attack updates it.
		if ( _hasVentPose ) _animation.SetPoseParameter( "VentPoses", Math.Clamp( _burstShots / 5f, 0, 1 ) );
	}

	/// <summary>
	/// Counter-Strike: Source draws its left-handed viewmodels (script BuiltRightHanded 0) mirrored.
	/// That describes the script's own viewmodel; GMod's c_ copies of them are mirrored already.
	/// </summary>
	void UpdateMirror()
	{
		if ( _mirroredModel == Renderer.Model ) return;
		var data = WeaponSetup.Of( _weapon )?.Data;
		if ( data is null ) return;
		_mirroredModel = Renderer.Model;
		var mirror = Renderer.Model.Name.EndsWith( "/" + ModelLoader.MirroredView, StringComparison.OrdinalIgnoreCase );
		Renderer.GameObject.LocalScale = mirror ? new Vector3( 1, -1, 1 ) : Vector3.One;
		_eventAttachments = data.BuiltRightHanded == false && !mirror ? MirrorTwins( Renderer.Model ) : [];
	}

	internal bool Mirrored => Renderer.IsValid() && Renderer.GameObject.LocalScale.y < 0;

	/// <summary>Counter-Strike hides the viewmodel, hands included, while looking through a scope.</summary>
	void UpdateScopeVisibility()
	{
		var scoped = GameObject.Tags.Has( "sniper_scoped" );
		if ( scoped == _scopeHidden ) return;
		_scopeHidden = scoped;
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
		{
			if ( renderer.SceneObject.IsValid() ) renderer.SceneObject.RenderingEnabled = !scoped;
		}
	}

	/// <summary>Places the animated attachment at the viewmodel's final transform for this frame.</summary>
	internal Vector3 DrawnPosition( GameObject attachment )
	{
		if ( !Renderer.IsValid() || attachment.Parent != Renderer.GameObject
			|| Renderer.GetAttachment( attachment.Name ) is not { } pose ) return attachment.WorldPosition;
		return DrawnPoint( pose.Position );
	}

	internal Vector3 DrawnPoint( Vector3 position )
		=> Renderer.WorldTransform.PointToWorld( Renderer.SceneModel.Transform.PointToLocal( position ) );

	/// <summary>Attachment rotations don't carry a mirrored viewmodel's reflection; reflect their directions instead.</summary>
	internal Vector3 DrawnDirection( Vector3 direction )
	{
		if ( !Mirrored ) return direction;
		var left = Renderer.WorldRotation.Left;
		return direction - 2 * direction.Dot( left ) * left;
	}

	internal void DelayRecoilReset( float delay )
	{
		_lastPrimaryShot = -delay;
		_burstShots = Math.Max( _burstShots, 1 );
	}

	void ResetBurst()
	{
		_burstShots = 0;
		if ( _hasVentPose ) _animation?.SetPoseParameter( "VentPoses", 0 );
	}

	public override void OnDeploy()
	{
		if ( _plainClips is not null ) SelectClips();
		ResetBurst();
		Play( _clips is null ? Draw : DrawClip );
	}

	public void SetPoseParameter( string name, float value )
	{
		if ( _animation?.IsReady == true ) _animation.SetPoseParameter( name, value );
	}

	/// <summary>Counter-Strike's ACT_VM_ATTACH_SILENCER / DETACH_SILENCER, then the clips of the new state.</summary>
	public void OnSilencer( bool silenced )
	{
		if ( _plainClips is null ) return;
		_reloading = false;
		_reloadFinish = null;
		var clip = silenced ? _plainClips.AttachSilencer : _plainClips.DetachSilencer;
		_clips = silenced && _silencedClips is not null ? _silencedClips : _plainClips;
		Play( clip ?? _clips.Idle );
	}

	public void OnSecondaryWindup()
	{
		_reloading = false;
		_reloadFinish = null;
		Play( _clips?.SecondaryWindup ?? _clips?.Idle );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( _clips is null ) return;
		BeginAttack();
		var swings = hitPoint.HasValue ? _hitSwings : _missSwings;
		if ( swings.Length > 0 )
		{
			_swingClip = PickSequence( swings );
			Play( _swingClip );
			return;
		}
		var clip = AttackClip();
		if ( clip == _plainClips.Fire && _primaryAttacks.Length > 1 ) clip = PickSequence( _primaryAttacks );
		else if ( clip == _silencedClips?.Fire && _silencedAttacks.Length > 1 ) clip = PickSequence( _silencedAttacks );
		else if ( clip == _plainClips.Burst && _burstAttacks.Length > 1 ) clip = PickSequence( _burstAttacks );
		// Later rounds of an authored burst are already in its clip.
		if ( clip is null ) return;
		FlashUnlessAuthored( clip );
		if ( _weapon is BulletWeapon gun && gun.Setup.Data?.ShotBrass is { } brass ) EjectShell( brass, ShellEjectGameObject );
		Play( clip, finishEvent: "AE_CL_CREATE_PARTICLE_BRASS" );
	}

	/// <summary>The secondary fire clip with its muzzle flash, and no tracer.</summary>
	public void OnAlternateAttack( bool muzzleFlash = true ) => OnAlternateAttack( null, muzzleFlash );

	internal void OnAlternateAttack( string clip, bool muzzleFlash )
	{
		if ( _clips is null ) return;
		BeginAttack();
		clip ??= string.IsNullOrEmpty( _clips.SecondaryFire ) ? _clips.Fire : _clips.SecondaryFire;
		if ( muzzleFlash && _weapon is not BulletWeapon { AlternateProjectile: Projectile.Kinds.ContactGrenade } ) FlashUnlessAuthored( clip );
		Play( clip );
	}

	internal void PlayMeleeSwing( string clip )
	{
		if ( _clips is null ) return;
		BeginAttack();
		_swingClip = clip;
		Play( clip );
	}

	internal void PlayPump()
	{
		_pumpAfterShot = false;
		Play( (_weapon as Weapon)?.SelectPumpClip() ?? _clips?.Pump );
	}

	internal void PlayBolt() => Play( _clips?.Bolt );

	internal void OnClawsChanged( bool holding )
	{
		if ( _clips is null ) return;
		// A remote pickup can start playing before the held object replicates.
		if ( holding && Current == _clips.Fire ) return;
		Play( holding ? IdleClip : _clips.Idle );
	}

	internal void PlayPhyscannonAttack( bool launch = false ) => Play( launch ? _clips?.SecondaryFire : _clips?.Fire );

	public void OnSqueeze() => Play( _clips?.SecondaryFire );

	public void OnThrow( string clip ) => Play( clip );
	internal bool TryInterruptReload( string clip ) => _reloading && _animation?.TryInterruptAction( Stance( clip ) ) == true;
	internal void PlaySequence( string clip ) => Play( clip, restart: false, blend: true );

	void BeginAttack()
	{
		_reloading = false;
		_reloadFinish = null;
		_pumpAfterShot = !string.IsNullOrEmpty( _clips.Pump ) && _weapon is not BulletWeapon { AutomaticPump: false }
			&& _weapon is not Weapon { PumpsAfterShot: false };
	}

	// Authored events own muzzle timing when the played clip has them. Brass is
	// only ever event driven: the shotgun ejects during its pump, the AR2 never.
	void FlashUnlessAuthored( string clip )
	{
		if ( _weapon is not Weapon { UseDefaultMuzzleFlash: false } && !_muzzleEventClips.Contains( clip ?? "" ) )
			MuzzleFlash( null, null );
	}

	protected string PickSequence( SourceModelSequenceData[] sequences ) => ModelSequences.Pick( sequences, Random.Shared, _animation.Current );

	string AttackClip()
	{
		if ( _clips.ThrowWindup is not null ) return _clips.ThrowWindup;
		var weapon = _weapon;
		if ( weapon is Weapon mounted && mounted.SelectAttackClip( _clips ) is { } selected ) return selected;
		if ( BeltClip( _clips.BeltFire ) is { } belt ) return belt;
		if ( weapon is BulletWeapon { UsesBurstFire: true } burst && _clips.Burst is not null ) return burst.BurstFollowUp ? null : _clips.Burst;
		if ( _deployedClips is null && _deployedFire is not null && weapon is Weapon { UsesDeployedClips: true } ) return _deployedFire;
		if ( _clips.Alternates ) return _alternateShots++ % 2 == 0 ? _clips.Fire : _clips.SecondaryFire;
		if ( _clips.LastShot is not null && weapon is (Weapon { UseEmptyAttack: true } or { UsesPrimaryClip: true, Clip1: 0 }) ) return _clips.LastShot;
		var resetTime = RecoilResetTime > 0 ? RecoilResetTime : Math.Max( 0.25f, (weapon?.PrimaryDelay ?? 0.1f) * 2 );
		if ( !ResetRecoilOnRelease && _lastPrimaryShot > resetTime ) _burstShots = 0;
		var recoil = _clips.Recoil;
		var fire = _burstShots > 0 && recoil.Length > 0 ? recoil[Math.Min( _burstShots - 1, recoil.Length - 1 )] : _clips.Fire;
		_burstShots++;
		_lastPrimaryShot = 0;
		return fire;
	}

	public override void OnDryFire() => Play( _clips is null ? Idle : _clips.DryFire ?? IdleClip );

	public override void OnReloadStart()
	{
		if ( _clips is null ) return;
		ResetBurst();
		_reloadFinish = null;
		_reloading = true;
		// Keep the initially selected tube reload through the last shell, after Clip1 has changed.
		_reloadFromEmptyTube = _weapon is { UsesPrimaryClip: true, Clip1: 0 } && _clips.EmptyTube is ({ }, { }, { });
		// A queued shell reload uses the pump as its opening animation.
		if ( _weapon is BulletWeapon { ReloadingDuringPump: true } )
		{
			if ( _pumpAfterShot ) PlayPump();
			return;
		}
		_pumpAfterShot = false;
		var reload = (_weapon as Weapon)?.SelectReloadClip()
			?? (_weapon is { UsesPrimaryClip: true, Clip1: 0 } ? _clips.EmptyReload ?? ReloadStages.Start : ReloadStages.Start);
		Play( reload );
		if ( !_clips.Incremental ) PlayReloadSound( reload );
	}

	// Some shotguns credit each shell at the end of its animation.
	protected virtual bool InsertEndsWithAmmo => false;

	public override void OnIncrementalReload()
	{
		if ( _clips is null ) return;
		if ( (InsertEndsWithAmmo || _weapon is BulletWeapon { AutomaticPump: false })
			&& (_weapon.Clip1 >= _weapon.PrimaryClipSize || _weapon.Ammo1 == 0) ) return;
		var insert = ReloadStages.Insert ?? ReloadStages.Start;
		Play( insert, continueAction: Current == ReloadStages.Start || Current == ReloadStages.Insert );
		PlayReloadSound( insert );
	}

	void PlayReloadSound( string clip )
	{
		if ( Sounds.WeaponSound( _weapon, "reload" ) is { } sound && _animation?.PlaysSound( clip, sound ) != true )
			Sounds.PlayWeaponSound( _weapon, sound );
	}

	public override void OnReloadFinish()
	{
		// A shot or an earlier cancel already ended this reload; don't replace that clip.
		if ( !_reloading ) return;
		if ( _weapon is BulletWeapon { ShotQueued: true } )
		{
			_reloading = false;
			return;
		}
		// Ammo replication can finish on the same frame as the last shell insert.
		// Let that insert complete before lowering the reload hand.
		if ( _clips.Incremental && !InsertEndsWithAmmo && Current == ReloadStages.Insert && !_animation.Finished )
		{
			_reloadFinish = ReloadStages.End ?? IdleClip;
			return;
		}
		_reloading = false;
		// A magazine can be ready while the action layer is still returning the hand to the grip.
		if ( !_clips.Incremental && _animation?.Current is { } current && _animation.ActionLayers.ContainsKey( current ) ) return;
		Play( ReloadStages.End ?? IdleClip );
	}

	public override void OnReloadCancel()
	{
		if ( _weapon is BulletWeapon { ShotQueued: true } ) return;
		var ready = _reloadFromEmptyTube && _weapon.Clip1 > 0 ? _clips.EmptyTubeReady : null;
		// Reload completion can replicate before cancellation. Replace the closing animation if it just started.
		if ( !_reloading && (ready is null || Current != ReloadStages.End) ) return;
		_reloadFinish = null;
		_reloading = false;
		Play( ready ?? ReloadStages.End ?? IdleClip );
	}

	protected override void OnDestroy()
	{
		_animation?.Dispose();
		_worldMuzzle?.Destroy();
		base.OnDestroy();
	}

	protected override void OnStart()
	{
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	/// <summary>
	/// Called by the weapon while the camera composes: an authored camera bone moves the real camera view, as in
	/// the citizen viewmodels. The viewmodel itself is placed from the view before that, see <see cref="Place"/>.
	/// </summary>
	public void UpdateCameraBone( ref CameraView view )
	{
		if ( !Renderer.IsValid() ) return;

		if ( !string.IsNullOrEmpty( CameraBone ) && Renderer.TryGetBoneTransformLocal( CameraBone, out var bone ) )
		{
			var scale = 0.5f;
			view.Position += view.Rotation * bone.Position * scale;
			view.Rotation *= bone.Rotation * scale;
		}
	}

	/// <summary>Places the viewmodel at the view, lagging after it when <see cref="LookInertia"/> is on.</summary>
	public void Place( in CameraView view )
	{
		var rotation = view.Rotation;
		var pivotOffset = Vector3.Zero;

		if ( LookInertia )
			rotation = ApplyLookInertia( view.Rotation, out pivotOffset );
		else
		{
			_lookInertiaFirstUpdate = true;
			_lookVelocity = Vector2.Zero;
		}

		_placementOffset = rotation * (_weapon is Weapon weaponWithOffset ? weaponWithOffset.ViewOffset( PositionOffset ) : PositionOffset);
		WorldPosition = view.Position + pivotOffset + _placementOffset;
		WorldRotation = rotation;
	}

	/// <summary>
	/// Follows the render-only camera shake after placement, without feeding it into look inertia. The final
	/// camera view is the pivot, which keeps the camera bone offsets.
	/// </summary>
	public void FollowCameraEffects( CameraComponent camera, in CameraView view )
	{
		var effects = CameraEffectSystem.Get( Scene );
		if ( effects is null ) return;

		effects.QueryOffsets( camera, out var offset, out var angles, out _ );
		var renderTransform = new Transform( view.Position + view.Rotation * offset, view.Rotation * angles );
		WorldTransform = renderTransform.ToWorld( view.Transform.ToLocal( WorldTransform ) );
	}

	Rotation ApplyLookInertia( Rotation rotation, out Vector3 pivotOffset )
	{
		var angles = rotation.Angles();
		var target = new Vector2( angles.pitch, angles.yaw );

		if ( _lookInertiaFirstUpdate )
		{
			_lookAngles = target;
			_lookVelocity = Vector2.Zero;
			_lookInertiaFirstUpdate = false;
		}
		else
		{
			// Follow yaw the short way round so crossing the -180/180 seam doesn't fling the spring.
			target.y = _lookAngles.y + Angles.NormalizeAngle( target.y - _lookAngles.y );
		}

		_lookAngles = Vector2.SpringDamp( _lookAngles, target, ref _lookVelocity, Time.Delta, LookInertiaFrequency, LookInertiaDamping );

		var laggedFull = new Angles( _lookAngles.x, _lookAngles.y, angles.roll ).ToRotation();
		var delta = laggedFull * rotation.Inverse;
		var lagged = Rotation.Slerp( Rotation.Identity, delta, LookInertiaAmount, clamp: false ) * rotation;

		var pivotLocal = Vector3.Forward * LookInertiaPivotDistance;
		pivotOffset = (rotation * pivotLocal) - (lagged * pivotLocal);

		return lagged;
	}
}
