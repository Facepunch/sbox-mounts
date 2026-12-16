using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox.UI;

namespace Source1.R2;

/// <summary>
/// Spawnable Pilot gear for the R2 mount: the Jump Kit helmet pickup (retail
/// mlt_hero_jack_helmet_static model, no backpack visuals) and the placeable zipline.
/// </summary>
[Library]
public static class PilotEquipment
{
	const string JumpKitTitle = "Pilot Jump Kit";
	internal const string JumpKitModel = "models/humans/heroes/mlt_hero_jack_helmet_static.mdl";
	const string ZiplineTitle = "Pilot Zipline";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return new( "r2", EntityKind.Pickup, "pilot_jump_kit", JumpKitTitle, JumpKitModel, null )
		{
			Description = "Equip the Pilot Jump Kit: wallrun, slide, double jump and ledge mantle.",
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.Root.Tags.Add( "prop" );
				var visual = new GameObject( p.Root, true, "Visual" );
				p.AddModel( visual );
				var collider = p.Root.AddComponent<BoxCollider>();
				collider.Center = Vector3.Up * 8f;
				collider.Scale = new Vector3( 18f, 18f, 16f );
				var body = p.Root.AddComponent<Rigidbody>();
				body.EnableImpactDamage = false;
				body.LinearDamping = 4f;
				body.AngularDamping = 4f;
				body.Locking = new() { Pitch = true, Roll = true };
				var item = p.Root.AddComponent<PilotJumpKitItem>();
				item.Visual = p.Renderer;
			}
		};

		yield return new( "r2", EntityKind.Building, "pilot_zipline", ZiplineTitle, null, null )
		{
			Description = "Placeable straight zipline. Press E to ride; jump or duck to leave.",
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.Root.Tags.Add( "zipline" );
				p.Root.AddComponent<PilotZipline>();
			}
		};
	}
}

/// <summary>
/// E toggles the local Pilot Jump Kit. Picking the kit up equips the pilot and destroys the helmet pickup;
/// no third-person backpack model or light is ever attached.
/// </summary>
[Title( "Titanfall 2 Pilot Jump Kit" )]
[Category( "Titanfall 2" )]
public sealed class PilotJumpKitItem : Component, Component.IPressable
{
	internal const float InteractRange = 200f;

	[Property] public SkinnedModelRenderer Visual { get; set; }
	bool _visualSeated;

	protected override void OnUpdate()
	{
		if ( _visualSeated ) return;
		if ( !Visual.IsValid() )
			Visual = GetComponentInChildren<SkinnedModelRenderer>( includeDisabled: true );
		if ( !Visual.IsValid() || Visual.GameObject == GameObject || Visual.Model is not { IsError: false } model ) return;
		// Seat the helmet flush on the collider base when the retail static model keeps a foot-origin pivot.
		var bounds = model.Bounds;
		Visual.GameObject.LocalPosition = new Vector3( -bounds.Center.x, -bounds.Center.y, -bounds.Mins.z );
		_visualSeated = true;
	}

	static bool CanInteract( PlayerController pilot ) =>
		pilot is { IsValid: true, Active: true }
		&& pilot.GetComponent<TitanPilot>() is not { IsPilotFree: false };

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e )
	{
		var equipped = e.Source is PlayerController pilot
			&& pilot.GameObject.GetComponent<PilotParkour>() is { Equipped: true };
		return new Component.IPressable.Tooltip(
			"Pilot Jump Kit",
			"bolt",
			equipped ? "Remove Pilot Jump Kit" : "Equip Pilot Jump Kit" );
	}

	bool Component.IPressable.CanPress( Component.IPressable.Event e ) =>
		Active && e.Source is PlayerController pilot && CanInteract( pilot );

	bool Component.IPressable.Press( Component.IPressable.Event e )
	{
		if ( e.Source is not PlayerController pilot || !CanInteract( pilot ) ) return false;
		if ( pilot.WorldPosition.Distance( WorldPosition ) > InteractRange ) return false;
		if ( Networking.IsActive && !Networking.IsHost )
		{
			RequestToggleOnHost( pilot.GameObject );
			return true;
		}
		return ApplyToggleOnHost( pilot );
	}

	[Rpc.Host]
	void RequestToggleOnHost( GameObject pilotObject )
	{
		if ( !Networking.IsHost || !pilotObject.IsValid() ) return;
		var pilot = pilotObject.GetComponent<PlayerController>();
		if ( !CanInteract( pilot ) ) return;
		if ( Rpc.Caller is not null && pilot.Network.Owner != Rpc.Caller ) return;
		if ( pilot.WorldPosition.Distance( WorldPosition ) > InteractRange ) return;
		ApplyToggleOnHost( pilot );
	}

	bool ApplyToggleOnHost( PlayerController pilot )
	{
		if ( !Active || !CanInteract( pilot ) ) return false;
		if ( pilot.GameObject.GetComponent<PilotParkour>() is { Equipped: true } equippedParkour )
		{
			PilotParkour.Unequip( pilot );
			equippedParkour.BroadcastUnequipSound();
			return true;
		}

		var parkour = PilotParkour.Equip( pilot );
		if ( !parkour.IsValid() ) return false;
		parkour.BroadcastEquipSound();
		GameObject.Destroy();
		return true;
	}
}

/// <summary>
/// Equipable Pilot Jump Kit controller: owns the retail movement parameters, camera modifiers, movement audio,
/// and the typed parkour state snapshot consumed by weapons and HUDs.
/// </summary>
[Title( "Titanfall 2 Pilot Parkour" )]
[Category( "Titanfall 2" )]
public sealed class PilotParkour : Component, IPilotParkourState, ICameraModifier, PlayerController.IEvents
{
	const float MaxCameraRollDegrees = 22f;
	const string WallrunAudio1P = "Jumpjet_Wallrun_Body_1P";
	const string WallrunAudio3P = "Jumpjet_Wallrun_Body_3P";

	internal PilotSettings Settings { get; private set; } = PilotSettings.RetailDefault;

	static PilotSettings? _cachedSettings;
	static SourceGameMount _cachedSettingsMount;

	[Sync( SyncFlags.FromHost )] public bool Equipped { get; internal set; }
	[Sync] public bool IsWallrunning { get; internal set; }
	[Sync] public int WallSide { get; internal set; }
	[Sync] public int LastWallSide { get; internal set; }
	[Sync] public Vector3 WallNormal { get; internal set; }
	[Sync] public bool IsSliding { get; internal set; }
	[Sync] public Vector3 SlideDirection { get; internal set; }
	[Sync] public bool IsMantling { get; internal set; }
	[Sync] public float MantleProgress { get; internal set; }
	[Sync] public bool IsLedgeHanging { get; internal set; }
	[Sync] public bool IsZiplining { get; internal set; }
	[Sync] public bool IsSprinting { get; internal set; }
	[Sync] public float DuckFraction { get; internal set; }
	[Sync] public float SlideBlend { get; internal set; }
	[Sync] public float WallrunBlend { get; internal set; }
	[Sync] public float SignedWallrunBlend { get; internal set; }
	[Sync] public int JumpSerial { get; internal set; }
	[Sync] public int LandSerial { get; internal set; }
	[Sync] public int WallkickSerial { get; internal set; }
	[Sync] public bool LastJumpWasDouble { get; internal set; }
	[Sync] public float LastLandingSpeed { get; internal set; }

	bool _modeActive;
	bool _wasEquipped;

	public bool IsParkourActive => Equipped && _modeActive;
	public bool BlocksWeaponUse => Equipped && IsMantling;

	PilotViewPoseState IPilotParkourState.ViewPoseState => ViewPoseState;
	internal PilotViewPoseState ViewPoseState => new(
		Equipped,
		IsParkourActive,
		_controller.IsValid() && _controller.IsOnGround,
		_controller.IsValid() && _controller.IsDucking,
		IsSprinting,
		IsSliding,
		IsWallrunning,
		WallSide,
		IsMantling,
		IsZiplining,
		DuckFraction,
		SlideBlend,
		WallrunBlend,
		JumpSerial,
		LandSerial,
		WallkickSerial,
		LastJumpWasDouble,
		LastLandingSpeed,
		SignedWallrunBlend,
		LastWallSide );

	internal bool HasFallDamageProtection => _sandboxFallDamage.IsValid() && !_sandboxFallDamage.Enabled;

	PlayerController _controller;
	Component _sandboxFallDamage;
	bool _restoreSandboxFallDamage;
	TimeUntil _retryFallDamageSource;
	PilotSpeedHud _speedHud;
	bool _soundsPreloaded;

	// Local camera presentation state.
	PilotDuckViewState _cameraDuck;
	PilotLandingSpring _landingSpring;
	float _cameraRoll;
	Rotation _mantleCameraOffset = Rotation.Identity;
	float _fovScale = 1f;
	float _sprintCameraBlend;
	float _cachedHostStandEyeHeight = 64f;
	float _lastCameraYaw;
	bool _hasLastCameraYaw;
	double _lastCameraTime = double.NegativeInfinity;

	// Third-person proxy lean smoothing.
	float _proxyBodyPitch;
	float _proxyBodyRoll;

	// Movement audio.
	MilesPlayer.Voices _wallrunVoices;
	MilesPlayer.Voices _wallrunIgnitionVoices;
	bool _wallrunSoundActive;
	bool _wallrunFirstPerson;
	float _wallrunProxyGrace;
	float _wallrunSustainRetry;
	MilesPlayer.Voices _freefallStartVoices;
	MilesPlayer.Voices _freefallBodyVoices;
	bool _freefallSoundActive;
	MilesPlayer.Voices _ziplineVoices;
	bool _ziplineSoundActive;
	bool _ziplineFirstPerson;
	float _ziplineProxyGrace;
	float _ziplineSustainRetry;

	int ICameraModifier.CameraOrder => 65;
	bool CanSendRpc => Networking.IsActive && !IsProxy && GameObject.IsValid() && !GameObject.IsDestroyed;

	/// <summary>Equips the Jump Kit on <paramref name="player"/> and persists it across death and respawn.</summary>
	public static PilotParkour Equip( PlayerController player )
	{
		if ( !player.IsValid() || !player.Scene.IsValid() || player.GameObject.IsDestroyed ) return null;
		var settings = ResolveSettings();
		var parkour = AttachEquipped( player, settings );
		if ( !parkour.IsValid() ) return null;
		player.Scene.GetSystem<PilotJumpKitPersistence>()?.Remember( player, settings );
		return parkour;
	}

	/// <summary>Removes the Jump Kit, restores the host controller and clears respawn persistence.</summary>
	public static bool Unequip( PlayerController player )
	{
		if ( !player.IsValid() || !player.Scene.IsValid() ) return false;
		player.Scene.GetSystem<PilotJumpKitPersistence>()?.Forget( player );
		var parkour = player.GameObject.GetComponent<PilotParkour>();
		if ( !parkour.IsValid() || !parkour.Equipped ) return false;

		parkour.Equipped = false;
		parkour.RestoreFallDamage();
		parkour.ResetTransientState();
		parkour.DestroySpeedHud();
		if ( player.GameObject.GetComponent<PilotMoveMode>() is { } mode )
			mode.Enabled = false;
		return true;
	}

	internal static PilotParkour AttachEquipped( PlayerController player, PilotSettings settings )
	{
		if ( !player.IsValid() || !player.Scene.IsValid() || player.GameObject.IsDestroyed ) return null;
		var existing = player.GameObject.Components.Get<PilotParkour>( FindMode.EverythingInSelf );
		var parkour = existing ?? player.GameObject.AddComponent<PilotParkour>();
		parkour.Settings = settings;
		parkour.Equipped = true;
		parkour.Enabled = true;
		parkour.UpdateFallDamageProtection();

		var mode = GetOrAddExisting<PilotMoveMode>( player.GameObject );
		mode.Parkour = parkour;
		mode.Enabled = true;

		if ( existing is null && player.GameObject.Network is { Active: true } network )
			network.Refresh();
		return parkour;
	}

	static T GetOrAddExisting<T>( GameObject target ) where T : Component, new() =>
		target.Components.Get<T>( FindMode.EverythingInSelf ) ?? target.AddComponent<T>();

	internal static PilotSettings ResolveSettings()
	{
		if ( Sandbox.Mounting.Directory.Get( "r2" ) is SourceGameMount { IsMounted: true } mount )
		{
			if ( _cachedSettings.HasValue && ReferenceEquals( _cachedSettingsMount, mount ) )
				return _cachedSettings.Value;
			var loaded = PilotSettings.Load( mount );
			_cachedSettingsMount = mount;
			_cachedSettings = loaded;
			return loaded;
		}
		return PilotSettings.RetailDefault;
	}

	[ConCmd( "r2_jumpkit", Help = "Toggle R2 Pilot Jump Kit parkour on the local player." )]
	static void ToggleJumpKitCommand()
	{
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() ) return;
		var player = scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.IsValid() && p.Active && !p.IsProxy );
		if ( !player.IsValid() ) return;
		if ( player.GetComponent<TitanPilot>() is { IsPilotFree: false } )
		{
			Log.Info( "Cannot toggle R2 Pilot Jump Kit while piloting a Titan." );
			return;
		}

		if ( Networking.IsActive && !Networking.IsHost )
		{
			if ( player.GameObject.GetComponent<PilotParkour>() is { IsValid: true } existing )
				existing.RequestToggleJumpKitOnHost();
			else
				Log.Info( "r2_jumpkit requires the host when PilotParkour is not attached yet; pick up a Pilot Jump Kit or run on the host." );
			return;
		}

		if ( player.GameObject.GetComponent<PilotParkour>() is { Equipped: true } )
		{
			Unequip( player );
			Log.Info( "R2 Pilot Jump Kit unequipped." );
		}
		else
		{
			Equip( player );
			Log.Info( "R2 Pilot Jump Kit equipped." );
		}
	}

	[Rpc.Host]
	void RequestToggleJumpKitOnHost()
	{
		if ( !Networking.IsHost || !GameObject.IsValid() ) return;
		var player = GetComponent<PlayerController>();
		if ( player is not { IsValid: true, Active: true } ) return;
		if ( Rpc.Caller is not null && player.Network.Owner != Rpc.Caller ) return;
		if ( player.GetComponent<TitanPilot>() is { IsPilotFree: false } ) return;
		if ( Equipped ) Unequip( player );
		else Equip( player );
	}

	protected override void OnAwake()
	{
		_controller = GetComponent<PlayerController>();
		Settings = ResolveSettings();
	}

	protected override void OnStart()
	{
		if ( _cachedSettingsMount is null )
			Settings = ResolveSettings();
	}

	protected override void OnUpdate()
	{
		if ( GameObject.IsDestroyed ) return;
		if ( !_controller.IsValid() ) _controller = GetComponent<PlayerController>();
		if ( !Equipped )
		{
			if ( _wasEquipped )
			{
				_wasEquipped = false;
				RestoreFallDamage();
				DestroySpeedHud();
				ResetTransientState();
				if ( !IsProxy && GameObject.Components.Get<PilotMoveMode>( FindMode.EverythingInSelf ) is { Enabled: true } existingMode )
					existingMode.Enabled = false;
			}
			return;
		}
		_wasEquipped = true;

		UpdateFallDamageProtection();
		PreloadMovementSounds();
		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		_landingSpring.Step( dt );
		UpdateWallrunJetAudio();
		UpdateFreefallJetAudio();
		UpdateZiplineAudio();
		UpdateProxyThirdPersonPose( dt );
		if ( IsProxy ) return;

		if ( Active && _controller is { IsValid: true, Active: true } && !GameObject.IsDestroyed )
		{
			var mode = GetOrAddExisting<PilotMoveMode>( GameObject );
			mode.Parkour = this;
			if ( !mode.Enabled ) mode.Enabled = true;
			if ( !mode.Mantle.IsActive ) mode.Mantle.WarmPresentation( mode );
			EnsureSpeedHud();
		}
	}

	protected override void OnDisabled()
	{
		_wasEquipped = false;
		RestoreFallDamage();
		StopWallrunJetSound( broadcast: false );
		StopFreefallJetSound( broadcast: false );
		StopZiplineSound( playDetach: false, broadcast: false );
		DestroySpeedHud();
		ResetTransientState();
	}

	protected override void OnDestroy()
	{
		_wasEquipped = false;
		RestoreFallDamage();
		StopWallrunJetSound( broadcast: false );
		StopFreefallJetSound( broadcast: false );
		StopZiplineSound( playDetach: false, broadcast: false );
		DestroySpeedHud();
		ResetTransientState();
	}

	internal void NotifyModeActive( bool active )
	{
		_modeActive = active;
		if ( !active )
		{
			if ( !IsProxy )
			{
				IsWallrunning = false;
				WallSide = 0;
				LastWallSide = 0;
				WallNormal = Vector3.Zero;
				IsSliding = false;
				SlideDirection = Vector3.Zero;
				IsMantling = false;
				MantleProgress = 0f;
				IsLedgeHanging = false;
				IsZiplining = false;
				IsSprinting = false;
				WallrunBlend = 0f;
				SignedWallrunBlend = 0f;
				SlideBlend = 0f;
				DuckFraction = 0f;
			}
			StopWallrunJetSound();
			StopFreefallJetSound();
			StopZiplineSound( playDetach: false );
		}
	}

	// -- Fall damage protection -----------------------------------------------------------------------------------------

	void UpdateFallDamageProtection()
	{
		if ( IsProxy && !Networking.IsHost ) return;
		if ( !_sandboxFallDamage.IsValid() )
		{
			if ( _retryFallDamageSource > 0f ) return;
			_retryFallDamageSource = 0.5f;
			var type = Game.TypeLibrary?.GetType( "PlayerFallDamage", exactFullName: true )?.TargetType;
			if ( type is null ) return;
			_sandboxFallDamage = GameObject.Components.Get( type, FindMode.EverythingInSelf );
			_restoreSandboxFallDamage = _sandboxFallDamage.IsValid() && _sandboxFallDamage.Enabled;
		}
		if ( _sandboxFallDamage.IsValid() && _sandboxFallDamage.Enabled ) _sandboxFallDamage.Enabled = false;
	}

	void RestoreFallDamage()
	{
		if ( IsProxy && !Networking.IsHost ) return;
		if ( _restoreSandboxFallDamage && _sandboxFallDamage.IsValid() && !GameObject.IsDestroyed )
			_sandboxFallDamage.Enabled = true;
		_restoreSandboxFallDamage = false;
		_sandboxFallDamage = null;
		_retryFallDamageSource = 0f;
	}

	// -- Local movement audio -------------------------------------------------------------------------------------------

	bool HasLocalMovementListener => !IsProxy && _controller is { IsValid: true, Active: true, ThirdPerson: false, UseCameraControls: true }
		&& Scene?.Camera is { IsValid: true, Active: true } camera && !camera.RenderExcludeTags.Has( "firstperson" );

	void PreloadMovementSounds()
	{
		if ( _soundsPreloaded ) return;
		_soundsPreloaded = true;
		var s = Settings;
		MilesPlayer.Preload(
		[
			s.SoundFreefallStart1P, s.SoundFreefallStart3P,
			s.SoundFreefallBody1P, s.SoundFreefallBody3P,
			s.SoundJumpJetBody1P, s.SoundJumpJetBody3P,
			s.SoundJumpJetBurstStart1P, s.SoundJumpJetBurstStart3P,
			s.SoundJumpJetBurst1P, s.SoundJumpJetBurst3P,
			s.SoundWallrunBody1P, s.SoundWallrunBody3P,
			s.SoundWallrunStart1P, s.SoundWallrunStart3P,
			s.SoundWallrunEnd1P, s.SoundWallrunEnd3P,
			s.SoundWallrunImpact, s.SoundWallrunFootstep,
			s.SoundSlideBoost1P, s.SoundSlideBoost3P,
			s.SoundSlideStart1P, s.SoundSlideStop1P,
			s.SoundGroundImpact, s.SoundLandDefault,
			s.SoundMantleLow, s.SoundMantleMedium, s.SoundMantle3P,
			"human_jump_default", "mantle_extralow", "mantle_idle",
			"player_zipline_attach", "3p_zipline_attach",
			"player_zipline_loop", "3p_zipline_loop",
			"player_zipline_detach", "3p_zipline_detach"
		] );
	}

	internal void PlayMovementSound( string event1P, string event3P = null, string fallbackEvent = null )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var firstPerson = HasLocalMovementListener;
		var name = firstPerson ? event1P : event3P ?? event1P;
		if ( string.IsNullOrWhiteSpace( name ) ) name = fallbackEvent;
		if ( string.IsNullOrWhiteSpace( name ) ) return;
		MilesPlayer.Play( name, GameObject, world: !firstPerson );
	}

	internal void NotifyJump( bool doubleJump, bool wallkick = false )
	{
		if ( IsProxy || !Equipped ) return;
		LastJumpWasDouble = doubleJump;
		if ( wallkick ) WallkickSerial++;
		else JumpSerial++;
		PlayJumpJetBurst( doubleJump );
		if ( CanSendRpc ) JumpJetSoundBroadcast( doubleJump );
	}

	internal void PlayJumpJetBurst( bool doubleJump = false )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		var firstPerson = HasLocalMovementListener;
		var settings = Settings;
		if ( doubleJump )
		{
			PlayJetCue( firstPerson ? settings.SoundJumpJetBurstStart1P : settings.SoundJumpJetBurstStart3P, firstPerson );
			PlayJetCue( firstPerson ? settings.SoundJumpJetBurst1P : settings.SoundJumpJetBurst3P, firstPerson );
		}
		else
		{
			PlayJetCue( firstPerson ? settings.SoundJumpJetBody1P : settings.SoundJumpJetBody3P, firstPerson );
		}
	}

	void PlayJetCue( string eventName, bool firstPerson )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) ) return;
		MilesPlayer.Play( eventName, GameObject, world: !firstPerson );
	}

	internal void BroadcastEquipSound()
	{
		if ( Networking.IsActive ) EquipSoundBroadcast();
		else PlayJumpJetBurst();
	}

	internal void BroadcastUnequipSound()
	{
		if ( Networking.IsActive ) UnequipSoundBroadcast();
		else PlayMovementSound( Settings.SoundSlideStop1P );
	}

	[Rpc.Broadcast]
	void EquipSoundBroadcast() => PlayJumpJetBurst();

	[Rpc.Broadcast]
	void UnequipSoundBroadcast() => PlayMovementSound( Settings.SoundSlideStop1P );

	[Rpc.Broadcast]
	void JumpJetSoundBroadcast( bool doubleJump )
	{
		if ( !IsProxy || !Equipped ) return;
		PlayJumpJetBurst( doubleJump );
	}

	// The retail body events in general.mbnk pair two WallrunBody beds with a finite JetStart_Flame ignition layer.
	// Sustain only the body beds so wallrunning never drops silent and 1P/3P switches never replay ignition.
	static bool IsWallJetIgnitionLayer( MilesBank.Layer layer ) =>
		layer.Sources.Any( s => s.Contains( "Jumpjet_JetStart_Flame_ST_v2_", StringComparison.OrdinalIgnoreCase ) );

	static bool IsWallJetBedLayer( MilesBank.Layer layer ) =>
		layer.Sources.Any( s => s.Contains( "jumpjet_wallrunbody_st_v1_", StringComparison.OrdinalIgnoreCase )
			|| s.Contains( "Jumpjet_WallrunBody_ST_v3_", StringComparison.OrdinalIgnoreCase ) );

	static bool IsRetailWallJetEvent( string name ) =>
		name.Equals( WallrunAudio1P, StringComparison.OrdinalIgnoreCase )
		|| name.Equals( WallrunAudio3P, StringComparison.OrdinalIgnoreCase );

	string ResolveWallrunEventName( bool firstPerson )
	{
		var name = firstPerson ? Settings.SoundWallrunBody1P : Settings.SoundWallrunBody3P;
		return string.IsNullOrWhiteSpace( name ) ? (firstPerson ? WallrunAudio1P : WallrunAudio3P) : name;
	}

	void PlayWallrunBed( string name, bool firstPerson, bool retail )
	{
		var voices = retail
			? MilesPlayer.Play( name, GameObject, world: !firstPerson, include: IsWallJetBedLayer )
			: MilesPlayer.Play( name, GameObject, world: !firstPerson );
		if ( retail && !voices.IsActive )
			voices = MilesPlayer.Play( name, GameObject, world: !firstPerson, include: layer => !IsWallJetIgnitionLayer( layer ) );
		_wallrunVoices = voices;
		_wallrunSustainRetry = 0.15f;
	}

	internal void StartWallrunJetSound( bool broadcast = true, bool perspectiveChange = false )
	{
		StopFreefallVoices();
		StopWallrunVoices();
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		_wallrunFirstPerson = HasLocalMovementListener;
		var name = ResolveWallrunEventName( _wallrunFirstPerson );
		var retail = IsRetailWallJetEvent( name );
		if ( retail && !perspectiveChange )
			_wallrunIgnitionVoices = MilesPlayer.Play( name, GameObject, world: !_wallrunFirstPerson, include: IsWallJetIgnitionLayer );
		PlayWallrunBed( name, _wallrunFirstPerson, retail );
		_wallrunSoundActive = true;
		_wallrunProxyGrace = IsProxy ? 0.35f : 0f;
		if ( broadcast && !perspectiveChange && CanSendRpc ) WallrunSoundBroadcast( true );
	}

	internal void StopWallrunJetSound( bool broadcast = true )
	{
		var wasActive = _wallrunSoundActive;
		StopWallrunVoices();
		if ( broadcast && wasActive && CanSendRpc ) WallrunSoundBroadcast( false );
	}

	void StopWallrunVoices()
	{
		if ( _wallrunVoices is not null )
		{
			_wallrunVoices.Stop( 0.06f );
			_wallrunVoices = null;
		}
		if ( _wallrunIgnitionVoices is not null )
		{
			_wallrunIgnitionVoices.Stop( 0.06f );
			_wallrunIgnitionVoices = null;
		}
		_wallrunSoundActive = false;
		_wallrunSustainRetry = 0f;
	}

	[Rpc.Broadcast]
	void WallrunSoundBroadcast( bool start )
	{
		if ( !IsProxy ) return;
		if ( start ) StartWallrunJetSound( broadcast: false );
		else StopWallrunJetSound( broadcast: false );
	}

	void UpdateWallrunJetAudio()
	{
		if ( !_wallrunSoundActive ) return;
		if ( _wallrunSustainRetry > 0f ) _wallrunSustainRetry -= Time.Delta;
		if ( IsProxy )
		{
			_wallrunProxyGrace -= Time.Delta;
			var grounded = _controller.IsValid() && _controller.IsOnGround;
			if ( _wallrunProxyGrace <= 0f && (!IsWallrunning || grounded) )
			{
				StopWallrunJetSound( broadcast: false );
				return;
			}
		}
		else
		{
			if ( _controller is not { IsValid: true, Active: true } || _controller.Mode is not PilotMoveMode mode
				|| !mode.Wallrun.IsActive || _controller.IsOnGround )
			{
				StopWallrunJetSound();
				return;
			}
			if ( _wallrunFirstPerson != HasLocalMovementListener )
			{
				StartWallrunJetSound( broadcast: false, perspectiveChange: true );
				return;
			}
		}

		if ( _wallrunSustainRetry <= 0f && _wallrunVoices is not { IsActive: true } )
		{
			var name = ResolveWallrunEventName( _wallrunFirstPerson );
			PlayWallrunBed( name, _wallrunFirstPerson, IsRetailWallJetEvent( name ) );
		}
	}

	internal bool PlayFreefallJetSound( bool broadcast = true )
	{
		StopFreefallVoices();
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return false;
		var firstPerson = HasLocalMovementListener;
		var start = firstPerson ? Settings.SoundFreefallStart1P : Settings.SoundFreefallStart3P;
		var body = firstPerson ? Settings.SoundFreefallBody1P : Settings.SoundFreefallBody3P;
		if ( !string.IsNullOrWhiteSpace( start ) )
			_freefallStartVoices = MilesPlayer.Play( start, GameObject, world: !firstPerson );
		if ( !string.IsNullOrWhiteSpace( body ) )
			_freefallBodyVoices = MilesPlayer.Play( body, GameObject, world: !firstPerson );
		_freefallSoundActive = (_freefallStartVoices?.IsActive ?? false) || (_freefallBodyVoices?.IsActive ?? false);
		if ( _freefallSoundActive && broadcast && CanSendRpc ) FreefallSoundBroadcast( true );
		return _freefallSoundActive;
	}

	internal void StopFreefallJetSound( bool broadcast = true )
	{
		var wasActive = _freefallSoundActive;
		StopFreefallVoices();
		if ( broadcast && wasActive && CanSendRpc ) FreefallSoundBroadcast( false );
	}

	void StopFreefallVoices()
	{
		if ( _freefallStartVoices is not null )
		{
			_freefallStartVoices.Stop( 0.06f );
			_freefallStartVoices = null;
		}
		if ( _freefallBodyVoices is not null )
		{
			_freefallBodyVoices.Stop( 0.06f );
			_freefallBodyVoices = null;
		}
		_freefallSoundActive = false;
	}

	[Rpc.Broadcast]
	void FreefallSoundBroadcast( bool start )
	{
		if ( !IsProxy || !Equipped ) return;
		if ( start ) PlayFreefallJetSound( broadcast: false );
		else StopFreefallJetSound( broadcast: false );
	}

	void UpdateFreefallJetAudio()
	{
		if ( !_freefallSoundActive ) return;
		var stillPlaying = (_freefallStartVoices?.IsActive ?? false) || (_freefallBodyVoices?.IsActive ?? false);
		var grounded = _controller.IsValid() && _controller.IsOnGround;
		if ( !stillPlaying || grounded || IsWallrunning || IsMantling || IsZiplining
			|| (!IsProxy && (_controller is not { IsValid: true, Active: true } || _controller.Mode is not PilotMoveMode)) )
		{
			StopFreefallJetSound( broadcast: !IsProxy );
		}
	}

	internal void StartZiplineSound( bool broadcast = true, bool perspectiveChange = false )
	{
		StopFreefallVoices();
		StopZiplineVoices();
		if ( Application.IsHeadless || Application.IsDedicatedServer || !Scene.IsValid() ) return;
		_ziplineFirstPerson = HasLocalMovementListener;
		if ( !perspectiveChange )
			PlayJetCue( _ziplineFirstPerson ? "player_zipline_attach" : "3p_zipline_attach", _ziplineFirstPerson );
		_ziplineVoices = MilesPlayer.Play( _ziplineFirstPerson ? "player_zipline_loop" : "3p_zipline_loop", GameObject, world: !_ziplineFirstPerson );
		_ziplineSoundActive = true;
		_ziplineProxyGrace = IsProxy ? 0.35f : 0f;
		_ziplineSustainRetry = 0.15f;
		if ( broadcast && !perspectiveChange && CanSendRpc ) ZiplineSoundBroadcast( true );
	}

	internal void StopZiplineSound( bool playDetach = true, bool broadcast = true )
	{
		var wasActive = _ziplineSoundActive;
		var firstPerson = _ziplineFirstPerson;
		StopZiplineVoices();
		if ( playDetach && wasActive )
			PlayJetCue( firstPerson ? "player_zipline_detach" : "3p_zipline_detach", firstPerson );
		if ( broadcast && wasActive && CanSendRpc ) ZiplineSoundBroadcast( false );
	}

	void StopZiplineVoices()
	{
		if ( _ziplineVoices is not null )
		{
			_ziplineVoices.Stop( 0.06f );
			_ziplineVoices = null;
		}
		_ziplineSoundActive = false;
		_ziplineSustainRetry = 0f;
	}

	[Rpc.Broadcast]
	void ZiplineSoundBroadcast( bool start )
	{
		if ( !IsProxy ) return;
		if ( start ) StartZiplineSound( broadcast: false );
		else StopZiplineSound( playDetach: true, broadcast: false );
	}

	void UpdateZiplineAudio()
	{
		if ( !_ziplineSoundActive ) return;
		if ( _ziplineSustainRetry > 0f ) _ziplineSustainRetry -= Time.Delta;
		if ( IsProxy )
		{
			_ziplineProxyGrace -= Time.Delta;
			if ( _ziplineProxyGrace <= 0f && !IsZiplining )
			{
				StopZiplineSound( playDetach: false, broadcast: false );
				return;
			}
		}
		else
		{
			if ( _controller is not { IsValid: true, Active: true } || _controller.Mode is not PilotMoveMode mode || !mode.IsZiplining )
			{
				StopZiplineSound( playDetach: false );
				return;
			}
			if ( _ziplineFirstPerson != HasLocalMovementListener )
			{
				StartZiplineSound( broadcast: false, perspectiveChange: true );
				return;
			}
		}

		if ( _ziplineSustainRetry <= 0f && _ziplineVoices is not { IsActive: true } )
		{
			_ziplineVoices = MilesPlayer.Play( _ziplineFirstPerson ? "player_zipline_loop" : "3p_zipline_loop", GameObject, world: !_ziplineFirstPerson );
			_ziplineSustainRetry = 0.15f;
		}
	}

	// -- Third-person proxy body pose & AnimGraph helpers ---------------------------------------------------------------

	void UpdateProxyThirdPersonPose( float dt )
	{
		if ( !IsProxy || Application.IsHeadless || Application.IsDedicatedServer || !_controller.IsValid() ) return;
		var renderer = _controller.Renderer;
		if ( !renderer.IsValid() ) return;

		var pose = PilotParkourRules.ComputeThirdPersonBodyPose(
			IsMantling, MantleProgress, IsWallrunning,
			WallSide, WallNormal, IsSliding, SlideBlend, SlideDirection );

		SetBodyAnimatorInt( renderer, "special_movement_states", pose.SpecialMoveState );
		SetBodyAnimatorBool( renderer, "b_climb", pose.Climbing );
		if ( IsWallrunning || IsMantling )
			SetBodyAnimatorBool( renderer, "b_grounded", true );
		if ( IsMantling && !IsLedgeHanging )
		{
			SetBodyAnimatorFloat( renderer, "move_z", 140f );
			SetBodyAnimatorFloat( renderer, "move_x", 80f );
			SetBodyAnimatorFloat( renderer, "move_groundspeed", 80f );
		}
		else if ( IsLedgeHanging )
		{
			SetBodyAnimatorFloat( renderer, "move_x", 0f );
			SetBodyAnimatorFloat( renderer, "move_y", 0f );
			SetBodyAnimatorFloat( renderer, "move_z", 0f );
			SetBodyAnimatorFloat( renderer, "move_groundspeed", 0f );
		}

		var rate = Math.Clamp( dt * 14f, 0f, 1f );
		_proxyBodyPitch = MathX.Lerp( _proxyBodyPitch, pose.PitchDegrees, rate, true );
		_proxyBodyRoll = MathX.Lerp( _proxyBodyRoll, pose.RollDegrees, rate, true );
		if ( MathF.Abs( _proxyBodyPitch ) > 0.05f || MathF.Abs( _proxyBodyRoll ) > 0.05f || pose.FacingDirection.HasValue )
		{
			var flatForward = renderer.WorldRotation.Forward.WithZ( 0 );
			var yaw = flatForward.LengthSquared > 0.001f
				? Rotation.LookAt( flatForward.Normal, Vector3.Up ).Yaw()
				: WorldRotation.Yaw();
			if ( pose.FacingDirection is { } facing )
			{
				var targetYaw = Rotation.LookAt( facing, Vector3.Up ).Yaw();
				yaw = Rotation.Slerp( Rotation.FromYaw( yaw ), Rotation.FromYaw( targetYaw ), Math.Clamp( dt * 12f, 0f, 1f ) ).Yaw();
			}
			renderer.WorldRotation = Rotation.FromYaw( yaw ) * Rotation.From( new Angles( _proxyBodyPitch, 0f, _proxyBodyRoll ) );
		}
	}

	internal void ResetThirdPersonBodyVisual()
	{
		_proxyBodyPitch = 0f;
		_proxyBodyRoll = 0f;
		if ( !_controller.IsValid() ) return;
		var renderer = _controller.Renderer;
		if ( !renderer.IsValid() ) return;
		SetBodyAnimatorInt( renderer, "special_movement_states", 0 );
		SetBodyAnimatorBool( renderer, "b_climb", false );
		var flatForward = renderer.WorldRotation.Forward.WithZ( 0 );
		if ( flatForward.LengthSquared > 0.001f )
			renderer.WorldRotation = Rotation.LookAt( flatForward.Normal, Vector3.Up );
	}

#pragma warning disable CS0618 // Keep AnimGraph1 compatibility alongside Animation.Parameters.
	internal static void SetBodyAnimatorInt( SkinnedModelRenderer renderer, string name, int value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}

	internal static void SetBodyAnimatorBool( SkinnedModelRenderer renderer, string name, bool value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}

	internal static void SetBodyAnimatorFloat( SkinnedModelRenderer renderer, string name, float value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}
#pragma warning restore CS0618

	// -- Landings -------------------------------------------------------------------------------------------------------

	internal void NotifyLanding( float impactSpeed )
	{
		if ( IsProxy ) return;
		LastLandingSpeed = impactSpeed;
		LandSerial++;
		TriggerLandingDip( impactSpeed );
		if ( impactSpeed > 220f )
		{
			var settings = Settings;
			var sound = impactSpeed > 420f ? settings.SoundGroundImpact : settings.SoundLandDefault;
			PlayMovementSound( sound, fallbackEvent: settings.SoundLandDefault );
		}
		StopWallrunJetSound();
		StopFreefallJetSound();
	}

	internal void TriggerLandingDip( float impactSpeed ) => _landingSpring.Trigger( impactSpeed );

	void PlayerController.IEvents.OnLanded( float distance, Vector3 velocity )
	{
		StopWallrunJetSound();
		StopFreefallJetSound();
	}

	void ResetTransientState()
	{
		StopWallrunVoices();
		StopFreefallVoices();
		StopZiplineVoices();
		ResetThirdPersonBodyVisual();
		if ( !IsProxy )
		{
			IsWallrunning = false;
			WallSide = 0;
			LastWallSide = 0;
			WallNormal = Vector3.Zero;
			IsSliding = false;
			SlideDirection = Vector3.Zero;
			IsMantling = false;
			MantleProgress = 0f;
			IsLedgeHanging = false;
			IsZiplining = false;
			IsSprinting = false;
			DuckFraction = 0f;
			SlideBlend = 0f;
			WallrunBlend = 0f;
			SignedWallrunBlend = 0f;
			LastJumpWasDouble = false;
			LastLandingSpeed = 0f;
		}
		_modeActive = false;
		ResetCameraState();
	}

	void ResetCameraState()
	{
		_cameraDuck.Reset();
		_landingSpring.Reset();
		_cameraRoll = 0f;
		_mantleCameraOffset = Rotation.Identity;
		_fovScale = 1f;
		_sprintCameraBlend = 0f;
		_cachedHostStandEyeHeight = 64f;
		_hasLastCameraYaw = false;
		_lastCameraTime = double.NegativeInfinity;
	}

	// -- Speed HUD ------------------------------------------------------------------------------------------------------

	void EnsureSpeedHud()
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;
		if ( _speedHud.IsValid() ) return;
		if ( !Scene.IsValid() ) return;
		var go = new GameObject( Scene, false, "Pilot Speed HUD" ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var screen = go.AddComponent<ScreenPanel>();
		screen.ZIndex = 95;
		var hud = go.AddComponent<PilotSpeedHud>();
		hud.Parkour = this;
		go.Enabled = true;
		_speedHud = hud;
	}

	void DestroySpeedHud()
	{
		if ( _speedHud.IsValid() && _speedHud.GameObject.IsValid() ) _speedHud.GameObject.Destroy();
		_speedHud = null;
	}

	// -- Camera ---------------------------------------------------------------------------------------------------------

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !Equipped || IsProxy || Scene.Camera != camera || !_controller.IsValid() ) return;
		if ( _controller.Mode is not PilotMoveMode mode )
		{
			GameObject.Components.Get<PilotMoveMode>( FindMode.EverythingInSelf )?.Mantle.HideArms();
			ResetCameraState();
			return;
		}

		var adsBlend = ReadActiveWeaponAdsBlend();
		var dt = _lastCameraTime != Time.NowDouble ? Math.Clamp( Time.Delta, 0f, 0.05f ) : 0f;
		_lastCameraTime = Time.NowDouble;

		var currentYaw = view.Rotation.Yaw();
		var yawRate = dt > 0.0001f && _hasLastCameraYaw ? Angles.NormalizeAngle( currentYaw - _lastCameraYaw ) / dt : 0f;
		_lastCameraYaw = currentYaw;
		_hasLastCameraYaw = true;

		var sprintingForCamera = IsSprinting && !IsSliding && !IsWallrunning && !IsMantling && !_controller.IsDucking;
		if ( dt > 0f )
		{
			var targetSprint = sprintingForCamera ? 1f : 0f;
			var sprintDuration = targetSprint > _sprintCameraBlend ? Settings.SprintStartFastDuration : Settings.SprintEndDuration;
			var sprintStep = sprintDuration > 0.01f ? dt / sprintDuration : 1f;
			_sprintCameraBlend = MathX.Lerp( _sprintCameraBlend, targetSprint, Math.Clamp( sprintStep, 0f, 1f ), true );
		}

		var horizontalSpeed = _controller.Velocity.WithZ( 0 ).Length;
		var targetRoll = 0f;
		var rollRate = Settings.WallrunViewTiltSpeed * 2.2f;
		var wallTiltNormal = IsWallrunning && mode.Wallrun.WallNormal.LengthSquared > 0.25f
			? mode.Wallrun.WallNormal
			: !IsMantling && mode.Wallrun.PredictedWallNormal.LengthSquared > 0.25f
				? mode.Wallrun.PredictedWallNormal
				: Vector3.Zero;
		if ( wallTiltNormal.LengthSquared > 0.25f )
		{
			targetRoll = PilotParkourRules.ComputeWallrunCameraRoll( view.Rotation.Right, wallTiltNormal, adsBlend, Settings );
			rollRate = Settings.WallrunViewTiltSpeed * 2.2f;
		}
		else if ( SlideBlend > 0.01f && mode.Slide.Direction.LengthSquared > 0.25f )
		{
			targetRoll = PilotParkourRules.ComputeSlideCameraRoll( view.Rotation.Right, mode.Slide.Direction, horizontalSpeed, adsBlend, Settings ) * SlideBlend;
			rollRate = IsSliding ? Settings.SlideViewTiltIncreaseSpeed * 2.4f : Settings.SlideViewTiltDecreaseSpeed * 3.2f;
		}
		else if ( _sprintCameraBlend > 0.001f )
		{
			targetRoll = PilotParkourRules.ComputeSprintCameraRoll( mode.RawInput.y, yawRate, _sprintCameraBlend, adsBlend, Settings );
			rollRate = 10f;
		}

		targetRoll = Math.Clamp( targetRoll, -MaxCameraRollDegrees, MaxCameraRollDegrees );
		if ( dt > 0f )
			_cameraRoll = MathX.Lerp( _cameraRoll, targetRoll, Math.Clamp( dt * rollRate, 0f, 1f ), true );

		var targetFovScale = PilotParkourRules.ComputeTargetFovScale( IsSliding, IsWallrunning, horizontalSpeed, adsBlend, Settings );
		if ( dt > 0f )
		{
			var fovTime = targetFovScale > _fovScale ? Settings.SlideFovLerpInTime : Settings.SlideFovLerpOutTime;
			var fovRate = fovTime > 0.01f ? 1f / fovTime : 6f;
			_fovScale = MathX.Lerp( _fovScale, targetFovScale, Math.Clamp( dt * fovRate, 0f, 1f ), true );
		}

		if ( mode.Mantle.IsActive )
		{
			mode.ClampMantleEyeAngles();
			var viewYaw = view.Rotation.Yaw();
			var clampedYaw = PilotParkourRules.ClampMantleViewYaw( viewYaw, mode.Mantle.WallNormal );
			var yawDelta = Angles.NormalizeAngle( clampedYaw - viewYaw );
			if ( MathF.Abs( yawDelta ) > 0.001f )
				view.Rotation = Rotation.FromYaw( yawDelta ) * view.Rotation;
		}

		if ( !_controller.ThirdPerson )
		{
			var crouchFraction = SmoothGroundCameraStance( mode, ref view );
			ApplyPilotEyeHeightAndSprintOffset( mode, crouchFraction, adsBlend, ref view );
			var targetMantleRot = mode.Mantle.IsActive
				? Rotation.From( new Angles( MathF.Sin( mode.Mantle.Progress * MathF.PI ) * (mode.Mantle.IsLedgeHang ? 3f : 6f), 0f, 0f ) )
				: Rotation.Identity;
			if ( dt > 0f )
				_mantleCameraOffset = Rotation.Slerp( _mantleCameraOffset, targetMantleRot, Math.Clamp( dt / MathF.Max( Settings.TraversalViewLerpInDuration, dt ), 0f, 1f ) );
			view.Rotation *= _mantleCameraOffset;
			var dipScale = 1f - adsBlend * 0.7f;
			view.Position += Vector3.Up * (_landingSpring.Offset * dipScale);
			if ( MathF.Abs( _cameraRoll ) > 0.01f )
				view.Rotation *= Rotation.From( new Angles( 0f, 0f, _cameraRoll ) );
			mode.Mantle.UpdateArmsPresentation( mode, camera, view );
		}
		else
		{
			mode.Mantle.HideArms();
			_cameraDuck.Reset();
			_mantleCameraOffset = Rotation.Identity;
			_sprintCameraBlend = 0f;
		}

		if ( MathF.Abs( _fovScale - 1f ) > 0.001f )
			view.FieldOfView = Math.Clamp( view.FieldOfView * _fovScale, 35f, 120f );
	}

	float ReadActiveWeaponAdsBlend()
	{
		var inventory = GetComponent<BaseInventoryComponent>();
		return inventory?.ActiveItem is Firearm { IsActive: true } firearm ? firearm.Aim : 0f;
	}

	float SmoothGroundCameraStance( PilotMoveMode mode, ref CameraView view )
	{
		// Host airborne duck shifts the body to preserve eye height; smoothing is view-only and grounding-only.
		if ( !_controller.IsOnGround || mode.Mantle.IsActive || mode.Wallrun.IsActive )
		{
			_cameraDuck.Reset();
			return _controller.IsDucking ? 1f : 0f;
		}
		var crouched = _controller.IsDucking;
		var fraction = _cameraDuck.Sample( Time.NowDouble, crouched, fastDown: mode.Slide.IsActive );
		var standEye = _controller.BodyHeight - _controller.EyeDistanceFromTop;
		var duckEyeFromTop = _controller.DuckedEyeDistanceFromTop
			?? (_controller.EyeDistanceFromTop - (_controller.HideBodyInFirstPerson ? 0f : 8f));
		var duckEye = _controller.DuckedHeight - duckEyeFromTop;
		var heightGap = standEye - duckEye;
		var offset = heightGap * ((crouched ? 1f : 0f) - fraction);
		if ( MathF.Abs( offset ) < 0.01f ) return fraction;
		var desired = view.Position + Vector3.Up * offset;
		if ( offset > 0f )
		{
			var hit = mode.TraceWallRay( view.Position, desired );
			if ( hit.StartedSolid ) return fraction;
			if ( hit.Hit ) desired = hit.EndPosition - Vector3.Up * MathF.Min( 0.5f, hit.Distance );
		}
		view.Position = desired;
		return fraction;
	}

	void ApplyPilotEyeHeightAndSprintOffset( PilotMoveMode mode, float crouchFraction, float adsBlend, ref CameraView view )
	{
		if ( mode.Mantle.IsActive ) return;
		if ( !_controller.IsDucking && !IsSliding && crouchFraction < 0.05f )
		{
			var measured = _controller.EyePosition.z - mode.WorldPosition.z;
			if ( float.IsFinite( measured ) && measured >= 40f && measured <= 84f )
				_cachedHostStandEyeHeight = measured;
		}

		var standOffset = PilotParkourRules.ComputeStandEyeHeightOffset( _cachedHostStandEyeHeight, crouchFraction, Settings );
		var sprintOffset = PilotParkourRules.ComputeSprintViewOffset( _sprintCameraBlend, adsBlend, Settings );
		var totalOffset = standOffset + sprintOffset;
		if ( MathF.Abs( totalOffset ) < 0.01f ) return;

		var desired = view.Position + Vector3.Up * totalOffset;
		if ( totalOffset > 0f )
		{
			var hit = mode.TraceWallRay( view.Position, desired );
			if ( hit.StartedSolid ) return;
			if ( hit.Hit ) desired = hit.EndPosition - Vector3.Up * MathF.Min( 0.5f, hit.Distance );
		}
		else
		{
			var minEyeZ = mode.WorldPosition.z + 16f;
			if ( desired.z < minEyeZ ) desired.z = minEyeZ;
		}
		view.Position = desired;
	}
}

/// <summary>Persists Jump Kit ownership across Sandbox death and respawn within the active scene.</summary>
public sealed class PilotJumpKitPersistence : GameObjectSystem<PilotJumpKitPersistence>
{
	readonly Dictionary<Guid, PilotSettings> _equipped = [];

	public PilotJumpKitPersistence( Scene scene ) : base( scene ) =>
		Listen( Stage.StartFixedUpdate, 5, ReapplyToRespawnedPlayers, nameof( ReapplyToRespawnedPlayers ) );

	internal static Guid OwnerKey( PlayerController player ) => player?.Network?.Owner?.Id ?? Guid.Empty;

	internal void Remember( PlayerController player, PilotSettings settings )
	{
		if ( !player.IsValid() ) return;
		_equipped[OwnerKey( player )] = settings;
	}

	internal void Forget( PlayerController player )
	{
		if ( !player.IsValid() ) return;
		_equipped.Remove( OwnerKey( player ) );
	}

	internal bool IsRemembered( PlayerController player ) =>
		player.IsValid() && _equipped.ContainsKey( OwnerKey( player ) );

	void ReapplyToRespawnedPlayers()
	{
		if ( _equipped.Count == 0 || !Scene.IsValid() ) return;
		if ( Networking.IsActive && !Networking.IsHost ) return;

		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.IsValid() || !player.Active || player.GameObject.IsDestroyed ) continue;
			if ( !_equipped.TryGetValue( OwnerKey( player ), out var settings ) ) continue;
			if ( player.GameObject.GetComponent<PilotParkour>() is { Equipped: true } ) continue;
			PilotParkour.AttachEquipped( player, settings );
		}
	}
}

/// <summary>Bounded local speed history. Samples carry real ages so low frame rates do not stretch the graph.</summary>
internal sealed class PilotSpeedTelemetry
{
	internal const int Capacity = 80;
	internal const float WindowSeconds = 8f;
	internal const float SampleInterval = 0.1f;
	// 1 unit = 1 inch = 0.0254 m; 1 u/s = 0.0254 * 3.6 = 0.09144 kph.
	internal const float UnitsPerSecondToKph = 0.09144f;

	readonly float[] _speeds = new float[Capacity];
	readonly double[] _times = new double[Capacity];
	int _start;
	double _time;
	double _lastSample = -1;

	internal int Count { get; private set; }
	internal float Current { get; private set; }
	internal float Vertical { get; private set; }
	internal float Peak { get; private set; }

	internal static float ToKph( float unitsPerSecond ) => unitsPerSecond * UnitsPerSecondToKph;
	internal float SpeedAt( int index ) => _speeds[(_start + index) % Capacity];
	internal float AgeAt( int index ) => (float)(_time - _times[(_start + index) % Capacity]);

	internal bool Record( float speed, float vertical, float delta )
	{
		if ( !float.IsFinite( speed ) || !float.IsFinite( vertical ) || !float.IsFinite( delta ) || speed < 0f || delta <= 0f )
			return false;
		if ( delta > 0.5f ) Suspend();
		_time += delta;
		Current = speed;
		Vertical = vertical;
		Peak = MathF.Max( Peak, speed );
		while ( Count > 0 && AgeAt( 0 ) >= WindowSeconds )
		{
			_start = (_start + 1) % Capacity;
			Count--;
		}
		if ( _lastSample >= 0 && _time - _lastSample < SampleInterval - 0.00001 ) return false;
		_lastSample = _time;
		if ( Count == Capacity )
		{
			_start = (_start + 1) % Capacity;
			Count--;
		}
		var slot = (_start + Count++) % Capacity;
		_speeds[slot] = speed;
		_times[slot] = _time;
		return true;
	}

	internal void Suspend()
	{
		_start = 0;
		Count = 0;
		_time = 0;
		_lastSample = -1;
		Current = Vertical = 0f;
	}

	internal void Reset()
	{
		Suspend();
		Peak = 0f;
	}
}

/// <summary>Local Pilot movement HUD drawn with an inline panel; no external stylesheet lookup.</summary>
[Title( "Titanfall 2 Pilot Speed HUD" )]
[Category( "Titanfall 2" )]
public sealed class PilotSpeedHud : Component
{
	const float Width = 264f;
	const float Height = 236f;
	const float MinimumGraphScaleKph = 60f;
	const float GraphScaleStepKph = 20f;

	[Property] public PilotParkour Parkour { get; set; }

	[ConVar( "r2_speed_hud", Help = "Show and record the local Pilot speed HUD (1/0)." )]
	public static bool ShowSpeedHud { get; set; } = true;

	internal readonly PilotSpeedTelemetry _telemetry = new();
	SpeedPanel _panel;
	bool _wasRecording;
	float _refresh;

	protected override void OnStart()
	{
		var screen = GetComponent<ScreenPanel>();
		if ( screen is null ) return;
		_panel = new SpeedPanel { Parent = screen.GetPanel(), Hud = this };
		_panel.Style.Position = PositionMode.Absolute;
		_panel.Style.Width = Width;
		_panel.Style.Height = Height;
		_panel.Style.Right = 32f;
		_panel.Style.Bottom = Length.Percent( 28f );
		_panel.Style.PointerEvents = PointerEvents.None;
	}

	protected override void OnDestroy()
	{
		if ( _panel is { IsValid: true } )
		{
			_panel.Parent = null;
			_panel.Delete( true );
		}
		_panel = null;
	}

	protected override void OnUpdate()
	{
		if ( _panel is not { IsValid: true } ) return;
		var parkour = Parkour;
		var controller = parkour is { IsValid: true, Active: true, Equipped: true } ? parkour.GetComponent<PlayerController>() : null;
		var visible = ShowSpeedHud && controller is { IsValid: true, Active: true } && controller.Mode is PilotMoveMode
			&& !controller.IsProxy && controller.Body.IsValid();
		_panel.DrawEnabled = visible;
		if ( !visible )
		{
			if ( _wasRecording ) _telemetry.Suspend();
			_wasRecording = false;
			return;
		}
		if ( !_wasRecording )
		{
			_refresh = 0f;
			_wasRecording = true;
		}

		var mantle = parkour.IsMantling;
		var velocity = controller.Body.Velocity;
		if ( mantle ) _telemetry.Suspend();
		else _telemetry.Record(
			PilotSpeedTelemetry.ToKph( velocity.WithZ( 0 ).Length ),
			PilotSpeedTelemetry.ToKph( velocity.z ),
			Time.Delta );

		_refresh -= Time.Delta;
		if ( _refresh > 0f ) return;
		_refresh = PilotSpeedTelemetry.SampleInterval;
		Refresh( parkour, controller, mantle );
	}

	void Refresh( PilotParkour parkour, PlayerController controller, bool mantle )
	{
		if ( _panel is not { IsValid: true } ) return;
		var vertical = MathF.Round( _telemetry.Vertical );
		if ( vertical == 0f ) vertical = 0f;
		_panel.SpeedText = mantle ? "--" : $"{_telemetry.Current:0}";
		_panel.PeakText = $"{_telemetry.Peak:0}";
		_panel.VerticalText = mantle ? "--" : $"{vertical:+0;-0;0}";
		_panel.StateText = parkour.IsZiplining ? "ZIPLINE"
			: mantle ? "MANTLE" : parkour.IsWallrunning ? "WALLRUN"
			: parkour.IsSliding ? "SLIDE" : !controller.IsOnGround ? "AIRBORNE"
			: parkour.IsSprinting ? "SPRINT" : "GROUND";

		var maximum = MinimumGraphScaleKph;
		for ( var i = 0; i < _telemetry.Count; i++ ) maximum = MathF.Max( maximum, _telemetry.SpeedAt( i ) );
		maximum = MathF.Ceiling( maximum / GraphScaleStepKph ) * GraphScaleStepKph;
		_panel.MaximumKph = maximum;
		_panel.ScaleText = $"0–{maximum:0}";
	}

	[ConCmd( "r2_speed_reset", Help = "Reset the local Pilot speed peak and eight-second history." )]
	public static void ResetSpeedHistory()
	{
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() ) return;
		foreach ( var hud in scene.GetAllComponents<PilotSpeedHud>() )
		{
			if ( !hud.IsValid() || hud.Parkour is not { IsValid: true } || hud.Parkour.IsProxy ) continue;
			hud._telemetry.Reset();
			hud._refresh = 0f;
		}
	}

	sealed class SpeedPanel : Panel
	{
		internal PilotSpeedHud Hud { get; set; }
		internal string SpeedText = "0";
		internal string PeakText = "0";
		internal string VerticalText = "0";
		internal string StateText = "GROUND";
		internal string ScaleText = "0–60";
		internal float MaximumKph = MinimumGraphScaleKph;
		internal bool DrawEnabled = true;

		public override void OnDraw( Painter painter )
		{
			if ( !DrawEnabled || Hud is not { IsValid: true } ) return;

			painter.Fill = new Color( 0.027f, 0.075f, 0.114f, 0.9f );
			painter.Stroke = Stroke.None;
			painter.Rect( new Rect( 0f, 0f, Width, Height ) );
			painter.Fill = new Color( 0.48f, 0.93f, 0.9f, 0.95f );
			painter.Rect( new Rect( 0f, 0f, 2f, Height ) );

			Label( painter, "PILOT / VELOCITY", 17f, 12f, 200f, 10f, new Color( 0.56f, 0.67f, 0.68f, 1f ) );
			painter.Fill = new Color( 0.48f, 0.93f, 0.9f, 1f );
			painter.Stroke = Stroke.None;
			painter.Rect( new Rect( Width - 22f, 15f, 5f, 5f ) );

			Label( painter, SpeedText, 15f, 26f, 190f, 48f, new Color( 0.9f, 0.96f, 0.98f, 1f ) );
			Label( painter, "KPH", Width - 52f, 58f, 38f, 12f, new Color( 0.56f, 0.67f, 0.68f, 1f ), TextFlag.RightTop );
			Label( painter, StateText, 17f, 92f, 230f, 11f, new Color( 0.48f, 0.93f, 0.9f, 1f ) );
			Label( painter, "PEAK", 17f, 120f, 48f, 10f, new Color( 0.56f, 0.67f, 0.68f, 1f ) );
			Label( painter, PeakText, 58f, 114f, 80f, 18f, new Color( 1f, 0.84f, 0.55f, 1f ) );
			Label( painter, "VERT", Width - 98f, 120f, 40f, 10f, new Color( 0.56f, 0.67f, 0.68f, 1f ) );
			Label( painter, VerticalText, Width - 56f, 116f, 42f, 14f, new Color( 0.9f, 0.96f, 0.98f, 1f ), TextFlag.RightTop );

			var graphLeft = 17f;
			var graphWidth = Width - 34f;
			var graphTop = 158f;
			var graphHeight = 46f;
			painter.Fill = new Color( 0.56f, 0.67f, 0.68f, 0.25f );
			painter.Rect( new Rect( graphLeft, graphTop + graphHeight, graphWidth, 1f ) );
			painter.Fill = new Color( 0.56f, 0.67f, 0.68f, 0.1f );
			painter.Rect( new Rect( graphLeft, graphTop + graphHeight * 0.5f, graphWidth, 1f ) );

			painter.Fill = new Color( 0.48f, 0.93f, 0.9f, 0.6f );
			for ( var i = 0; i < Hud._telemetry.Count; i++ )
			{
				var age = Hud._telemetry.AgeAt( i );
				var x = graphLeft + (1f - age / PilotSpeedTelemetry.WindowSeconds) * graphWidth - 2f;
				var height = Math.Clamp( Hud._telemetry.SpeedAt( i ) / MathF.Max( MaximumKph, 1f ), 0f, 1f ) * graphHeight;
				if ( height > 0.5f ) painter.Rect( new Rect( x, graphTop + graphHeight - height, 2f, height ) );
			}

			Label( painter, "8s / HORIZONTAL WORLD", 17f, Height - 22f, 160f, 9f, new Color( 0.56f, 0.67f, 0.68f, 1f ) );
			Label( painter, ScaleText, Width - 80f, Height - 22f, 63f, 9f, new Color( 0.56f, 0.67f, 0.68f, 1f ), TextFlag.RightTop );
		}

		static void Label( Painter painter, string text, float x, float y, float width, float size, Color color, TextFlag align = TextFlag.LeftTop )
		{
			painter.TextStyle = new TextStyle { Color = color, FontSize = size, Alignment = align };
			painter.Text( text, new Rect( x, y, width, size + 8f ) );
		}
	}
}
