using System;
using System.IO;
using Sandbox.Npcs;

namespace Source1.R2;

/// <summary>
/// The parts of a Titanfall 2 gun read from its script at runtime: aiming down the sights (attack2 held), spread by stance and
/// its per-shot kick, the view kick springs, bolts, the EVA-8's blast, the Devotion's spin-up and the RUI crosshair. Also the
/// multiplayer mechanics layered on top: rolled attachments, the Charge Rifle's charge cycle, the L-STAR's heat cycle, the
/// Kraber's rechamber cycle, grenadier/anti-titan projectiles and the Archer's lock-on.
/// </summary>
public sealed partial class Firearm : PlayerController.IEvents
{
	/// <summary>Titanfall's zoom_fov values are degrees on its default 70 degree lens ("26.26 //3x zoom").</summary>
	const float DefaultFov = 70;
	/// <summary>A crouched pilot's viewmodel drop (client.dll 0x1800D21A9), scaled by ADS suppression.</summary>
	const float DuckViewModelOffset = -0.75f;
	const float ArcherLockSeconds = 0.6f;
	const float ArcherLockRange = 8000f;
	/// <summary>Targets within this cone of the view can be locked by the Archer.</summary>
	static readonly float ArcherLockCosine = MathF.Cos( 14f.DegreeToRadian() );

	WeaponScriptData _effectiveScript;
	WeaponScriptData Script => _effectiveScript ?? Setup.Data as WeaponScriptData;
	internal WeaponScriptData ScriptData => Script;
	bool LocalPlayer => HasOwner && !NpcControlled && !Owner.IsProxy;

	float _zoom;
	float _spread = -1;
	float _kick;
	TimeSince _sinceKick;
	float _lookScale = 1;
	bool _aiming;
	float _crouch;
	ViewModel _countersOn;
	WeaponScriptData _countersScript;

	// Rolled attachments ([Sync] from the host) and the instance-local script they produce.
	[Sync( SyncFlags.FromHost ), Change( nameof( OnModsRolledChanged ) )] bool ModsRolled { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnModSelectionChanged ) )] string ModSelection { get; set; } = "";
	string _appliedSelection;
	bool _modsBusy;

	// Charge Rifle / Cold War charge cycle.
	WeaponChargeState _charge;
	MilesPlayer.Voices _chargeSound;
	bool _chargeSoundOn;

	// L-STAR heat cycle.
	WeaponHeatState _heat;
	[Sync( SyncFlags.FromHost )] double HeatVentUntil { get; set; }
	bool _ownerHeatFiring;
	double _lastHeatTick = double.NaN;
	double _lastHeatReload = double.NaN;

	// Devotion spin-up, published from the firing owner to every peer.
	[Sync] float SpinUpFraction { get; set; }
	WeaponSpinUpState _spinState;

	// Kraber rechamber cycle: preserved across holstering, completed when the gun comes back up.
	WeaponRechamberState _rechamber;
	int _playedRechamberSerial;
	double _lastRechamberTick = double.NaN;
	bool _reloadStartedEmpty;

	// 3P / dropped model bodygroup application cache.
	(Model Model, WeaponScriptData Script) _worldBodyGroups;
	(Model Model, WeaponScriptData Script) _droppedBodyGroups;

	// Archer lock-on.
	GameObject _archerTarget;
	float _archerLockProgress;
	bool _archerLocked;

	/// <summary>How far the gun is aimed down its sights, eased.</summary>
	internal float Aim => _zoom * _zoom * (3 - 2 * _zoom);

	/// <summary>weapon_is_firing: the weapon's firing state, a shot within its refire time.</summary>
	internal bool Firing => TimeSinceShoot < Math.Max( PrimaryDelay, 0.05f ) + 0.05f;

	/// <summary>The pilot parkour controller's state only while its movement mode owns the pilot.</summary>
	IPilotParkourState ActiveParkour => Owner.IsValid() && Owner.GetComponent<PilotParkour>() is { IsParkourActive: true } parkour ? parkour : null;
	bool BlockedByParkour => ActiveParkour is { BlocksWeaponUse: true };

	internal float ChargeFraction => Script is { } script && ChargeProfileOf( script ) is { Valid: true } profile ? _charge.Fraction( profile, Time.NowDouble ) : 0f;
	internal bool HeatVenting => Script is { } script && HeatProfileOf( script ).Valid && Time.NowDouble < Math.Max( HeatVentUntil, _heat.VentUntil );
	internal bool IsRechambering => _rechamber.Active;
	internal bool ArcherLocked => _archerLocked;
	internal float ArcherLockProgress => Math.Clamp( _archerLockProgress, 0f, 1f );
	internal GameObject ProjectileAttackerRoot
	{
		get
		{
			var holder = AimIgnoreRoot;
			return holder.IsValid() ? holder.Root : GameObject.Root;
		}
	}

	float IWeaponMovementModifier.MoveSpeedScale => IsHeld && IsActive ? MathX.Lerp( 1, Script?.AdsMoveSpeed ?? 1, _zoom ) : 1f;
	bool IWeaponMovementModifier.BlocksSprint => IsHeld && IsActive
		&& (_zoom > 0 || IsReloading || (!(Script?.PrimaryFireDoesNotBlockSprint ?? false) && (Firing || _charge.Charging)));

	protected override void OnStart()
	{
		base.OnStart();
		TryUpdateMods();
		RegisterHeatRecovery( Script );
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		if ( WasDropped && UsesAmmo && !UsesClips && PrimaryAmmoType is not null )
			StartingAmmo = 0;
		base.OnAdded( inventory );
		RegisterHeatRecovery( Script );
	}

	protected override void OnRemoved( BaseInventoryComponent inventory )
	{
		StopHeatRun( Script );
		base.OnRemoved( inventory );
	}

	void OnModsRolledChanged( bool previous, bool rolled ) => TryUpdateMods();
	void OnModSelectionChanged( string previous, string selection ) => TryUpdateMods();

	void TryUpdateMods()
	{
		if ( _modsBusy || Setup.Data is not WeaponScriptData shared ) return;
		if ( shared.ClassName?.StartsWith( "mp_titanweapon_", StringComparison.OrdinalIgnoreCase ) == true ) return;
		if ( Networking.IsHost && !ModsRolled )
		{
			if ( NpcControlled ) return;
			_modsBusy = true;
			try
			{
				var rolled = shared.AvailableMods.Count > 0 ? WeaponModProfile.RollRandom( shared.AvailableMods, Random.Shared ) : [];
				ModSelection = rolled.Length > 0 ? string.Join( ';', rolled ) : "";
				ModsRolled = true;
			}
			finally { _modsBusy = false; }
		}
		if ( !ModsRolled ) return;
		var selection = ModSelection ?? "";
		if ( selection == _appliedSelection ) return;
		_modsBusy = true;
		try { ApplyModSelection( selection, shared ); }
		finally { _modsBusy = false; }
	}

	void ApplyModSelection( string selection, WeaponScriptData shared )
	{
		var selected = selection.Split( ';', StringSplitOptions.RemoveEmptyEntries );
		if ( selected.Length > 0 && !WeaponModProfile.IsValidSelection( selected ) ) selected = [];
		if ( selected.Length > 0 ) selected = selected.Where( id => shared.AvailableMods.Contains( id, StringComparer.Ordinal ) ).ToArray();
		var effective = shared;
		if ( selected.Length > 0 )
		{
			try
			{
				effective = shared.CloneWithMods( selected );
			}
			catch ( InvalidDataException e )
			{
				Log.Trace( $"Couldn't apply weapon mods for {shared.ClassName}: {e.Message}" );
			}
		}
		_effectiveScript = effective;
		_appliedSelection = selection;
		var clipSize = effective.ClipSize > 0 ? effective.ClipSize : shared.ClipSize;
		if ( clipSize > 0 )
		{
			var wasFull = ClipMaxSize > 0 && Clip1 >= ClipMaxSize;
			ClipMaxSize = clipSize;
			if ( Networking.IsHost && wasFull ) Clip1 = clipSize;
		}
		PartialReloadTime = effective.ReloadTime ?? effective.ReloadEmptyTime ?? 0;
		EmptyReloadTime = effective.ReloadEmptyTime ?? PartialReloadTime;
		if ( !IncrementalReloading && PartialReloadTime > 0 ) ReloadTime = PartialReloadTime;
		_countersScript = null;
		_worldBodyGroups = default;
		_droppedBodyGroups = default;
		UpdateWorldBodyGroups( effective );
		InvalidateViewGroups();
		if ( WeaponModel is ViewModel view ) UpdateScope( view, Script, IsScoped( Script ) );
	}

	void UpdateWorldBodyGroups( WeaponScriptData script )
	{
		if ( script is null ) return;
		var shared = Setup.Data as WeaponScriptData;
		ApplyModelBodyGroups( WorldModel, script, shared, ref _worldBodyGroups );
		ApplyModelBodyGroups( DroppedGameObject, script, shared, ref _droppedBodyGroups );
	}

	static void ApplyModelBodyGroups( GameObject container, WeaponScriptData script, WeaponScriptData shared, ref (Model Model, WeaponScriptData Script) cache )
	{
		if ( !container.IsValid() ) return;
		var renderer = container.GetComponentInChildren<SkinnedModelRenderer>( true );
		if ( !renderer.IsValid() || renderer.Model is not { IsError: false } model ) return;
		if ( cache.Model == model && cache.Script == script ) return;
		cache = (model, script);
		if ( shared is not null )
			foreach ( var group in shared.BodyGroups.Keys )
				if ( !script.BodyGroups.ContainsKey( group ) && model.Parts.Get( group ) is not null )
					renderer.SetBodyGroup( group, 0 );
		foreach ( var (group, choice) in script.BodyGroups )
			if ( model.Parts.Get( group ) is not null )
				renderer.SetBodyGroup( group, choice );
	}

	// R2 firearms bind attack2 strictly to ADS, never to BaseCombatWeapon.SecondaryAttack (prevents RMB from cancelling reloads).
	protected override bool WantsSecondaryAttack() => false;

	internal override string SelectIdleClip( WeaponClips clips ) => WeaponModel is WeaponViewModel vm ? vm.OneHandedIdleClip : null;
	internal override string SelectAttackClip( WeaponClips clips ) => WeaponModel is WeaponViewModel vm ? vm.OneHandedAttackClip : null;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		CanCancelReload = IncrementalReloading && Clip1 > 0;
		TryUpdateMods();
		var script = Script;
		RegisterHeatRecovery( script );
		UpdateWorldBodyGroups( script );
		TickHostHeat( script );
		TickRechamber( script );
		if ( script is { } held && IsHeld && !HeatProfileOf( held ).Valid ) Regenerate( held );
		if ( !LocalPlayer || script is not { } s || !IsActive )
		{
			ResetAim();
			return;
		}

		var parkour = ActiveParkour;
		var blocked = parkour is { BlocksWeaponUse: true };
		var wants = !blocked && s.ZoomFov > 0 && !IsReloading && !IsDeploying
			&& (Input.Down( "attack2" ) || (s.AttackPressesAds && Input.Down( "attack1" ) && HasPrimaryAmmo()));
		if ( wants != _aiming )
		{
			_aiming = wants;
			if ( s.SoundKeys?.GetValueOrDefault( wants ? "sound_zoom_in" : "sound_zoom_out" ) is { Length: > 0 } zoom )
				MilesPlayer.Play( zoom, GameObject, world: false );
		}
		var time = wants ? s.ZoomTimeIn : s.ZoomTimeOut;
		_zoom = time > 0 ? Math.Clamp( _zoom + (wants ? Time.Delta : -Time.Delta) / time, 0, 1 ) : wants ? 1 : 0;
		if ( WeaponModel is WeaponViewModel view )
		{
			view.AdsFraction = Aim;
			view.MoveSpeed = Owner.IsValid() ? Owner.Velocity.WithZ( 0 ).Length : 0;
			var (crouched, _, _, sprinting) = Stance();
			var canSprintFire = s.PrimaryFireDoesNotBlockSprint;
			if ( parkour is not null )
			{
				var pose = parkour.ViewPoseState;
				_crouch = Math.Clamp( pose.DuckFraction, 0f, 1f );
				view.SetPilotPose( pose );
				view.CrouchFraction = _crouch;
				view.Sprinting = pose.IsSprinting && !pose.IsWallrunning && !pose.IsSliding && _zoom <= 0 && !IsReloading && (canSprintFire || _sinceKick > 0.5f);
				view.SprintCycleTime = s.SprintCycleTime;
				UpdateSprintView( false );
			}
			else
			{
				view.SetPilotPose( default );
				_crouch = Math.Clamp( _crouch + (crouched ? Time.Delta : -Time.Delta) / 0.25f, 0, 1 );
				view.CrouchFraction = _crouch;
				// Shooting or aiming brings the gun up out of the sprint; it goes back down once neither has happened for a moment.
				view.Sprinting = sprinting && _zoom <= 0 && !IsReloading && (canSprintFire || _sinceKick > 0.5f);
				view.SprintCycleTime = s.SprintCycleTime;
				UpdateSprintView( sprinting );
			}
			// Retried until the viewmodel's own model has loaded, and rebuilt if rolled attachments swap the sight/UI set.
			if ( (_countersOn != view || _countersScript != s) && view.Renderer?.SceneModel.IsValid() == true
				&& AmmoCounter.Rebuild( view, this, s.AmmoCounters, ContentMount ) )
			{
				_countersOn = view;
				_countersScript = s;
			}
			// The scope view only once the scope threshold is reached.
			UpdateScope( view, s, IsScoped( s ) );
		}
		else if ( parkour is not null )
		{
			_crouch = Math.Clamp( parkour.ViewPoseState.DuckFraction, 0f, 1f );
			UpdateSprintView( false );
		}
		SetMoveSpeed( MathX.Lerp( 1, s.AdsMoveSpeed, _zoom ) );

		// The cone settles towards the stance's own; the crosshair would jump on landing otherwise.
		var target = StanceSpread( s );
		_spread = _spread < 0 ? target : MathX.Lerp( _spread, target, 1 - MathF.Exp( -12 * Time.Delta ) );
		UpdateKick( s, Time.Delta );
		UpdatePunch();
		UpdateSmartAmmo( s );
		UpdateArcherLock( s );
		UpdateCharge( s );
	}

	protected override void OnHolstered()
	{
		if ( Script is { RechamberTime: > 0 } ) _rechamber = _rechamber.Tick( Time.NowDouble, canAnimate: false );
		StopHeatRun( Script );
		StopSpinUp();
		ResetAim();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		if ( Script is { RechamberTime: > 0 } ) _rechamber = _rechamber.Tick( Time.NowDouble, canAnimate: false );
		StopHeatRun( Script );
		StopSpinUp();
		ResetAim();
		_chargeSound?.Stop();
		_chargeSound = null;
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		Scene?.GetSystem<R2HeatRecoverySystem>()?.Unregister( this );
		StopHeatRun( Script );
		ResetAim();
		_chargeSound?.Stop();
		_chargeSound = null;
		base.OnDestroy();
	}

	void ResetAim()
	{
		_zoom = 0;
		_aiming = false;
		_lookScale = 1;
		_sprintView = 0;
		_sprintViewOn = false;
		_kickOffset = _kickVelocity = default;
		_punchAngle = _punchVelocity = default;
		ClearArcherLock();
		CancelCharge();
		ClearSmartAmmo();
		if ( WeaponModel is WeaponViewModel viewModel )
		{
			viewModel.SetPilotPose( default );
			viewModel.AdsFraction = 0;
		}
		if ( WeaponModel is ViewModel view )
		{
			view.Sprinting = false;
			if ( Script is { } script ) UpdateScope( view, script, false );
		}
		SetMoveSpeed( 1 );
	}

	void OnMechanicsReloadStarted()
	{
		_reloadStartedEmpty = Clip1 == 0;
		CanCancelReload = IncrementalReloading && Clip1 > 0;
		StopHeatRun( Script );
		StopSpinUp();
		CancelCharge();
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( Script is not { } script ) return;
		var completed = Clip1 > 0;
		if ( HeatProfileOf( script ).Valid && completed )
		{
			_heat = default;
			_ownerHeatFiring = false;
			if ( Networking.IsHost ) HeatVentUntil = 0;
		}
		if ( script.RechamberTime > 0 ) _rechamber = _rechamber.ReloadFinished( _reloadStartedEmpty, completed );
		_reloadStartedEmpty = false;
	}

	public override void DryFire()
	{
		// L-STAR's minimum-to-start gate waits for heat recovery; it is not an empty magazine.
		if ( Script is { } script && HeatProfileOf( script ).Valid && Clip1 > 0 ) return;
		base.DryFire();
	}

	// -- Attachments ----------------------------------------------------------------------------------------------------

	void InvalidateViewGroups() => OnViewGroupsInvalidated();

	// -- Charge Rifle / Cold War ----------------------------------------------------------------------------------------

	WeaponChargeProfile ChargeProfileOf( WeaponScriptData script )
	{
		if ( script is null || NpcControlled || script.ChargeTime <= 0 ) return default;
		var reserveFed = script.ClipSize == 0 && script.PrimaryAmmo is not null;
		var maxReserve = reserveFed ? Math.Clamp( script.StockpileMax > 0 ? script.StockpileMax : 20, 1, 10000 ) : 1;
		var initialReserve = reserveFed ? Math.Clamp( script.DefaultClip ?? maxReserve, 0, maxReserve ) : 1;
		return new WeaponChargeProfile
		{
			Enabled = true,
			ChargeSeconds = script.ChargeTime,
			DrainSeconds = Math.Max( script.ChargeCooldownTime, 0.05f ),
			DrainDelay = Math.Max( 0f, script.ChargeCooldownDelay ),
			InitialReserve = initialReserve,
			MaximumReserve = maxReserve,
			InfiniteReserve = !reserveFed
		};
	}

	bool CanChargeFire( WeaponScriptData script )
	{
		if ( !HasPrimaryAmmo() ) return false;
		if ( !IsHeld ) return true;
		if ( !UsesPrimaryClip ) return !UsesAmmo || Ammo1 >= Math.Max( 1, script.AmmoPerShot );
		var minimum = HeatProfileOf( script ).Valid && IsHeatFiringRun ? script.AmmoPerShot : Math.Max( script.AmmoPerShot, script.AmmoMinToFire );
		return Clip1 >= minimum;
	}

	void UpdateCharge( WeaponScriptData script )
	{
		var profile = ChargeProfileOf( script );
		if ( !profile.Valid )
		{
			CancelCharge();
			return;
		}
		var now = Time.NowDouble;
		if ( BlockedByParkour || IsReloading || IsDeploying )
		{
			CancelCharge();
			return;
		}
		var held = Input.Down( "attack1" );
		if ( !held )
		{
			if ( _charge.Charging )
			{
				if ( !script.ChargeRequireInputHeld )
				{
					// Cold War commits to discharging its burst once the charge starts.
					if ( _charge.Fraction( profile, now ) >= 1f )
					{
						if ( script.ChargeSoundStopWhenFull ) StopChargeSound();
						if ( CanChargeFire( script ) ) FireCharged( script, now );
						else CancelCharge();
					}
					return;
				}
				if ( !script.ChargeEndForcesFire && _charge.Fraction( profile, now ) >= 1f && CanChargeFire( script ) )
				{
					FireCharged( script, now );
					_charge.Release( profile, now );
					return;
				}
				_charge.Release( profile, now );
				StopChargeSound();
			}
			if ( _charge.FiredOnPress ) _charge.Release( profile, now );
			return;
		}
		if ( _charge.Charging )
		{
			if ( _charge.Fraction( profile, now ) < 1f ) return;
			if ( script.ChargeSoundStopWhenFull ) StopChargeSound();
			if ( !script.ChargeEndForcesFire && script.ChargeRequireInputHeld ) return;
			if ( !CanChargeFire( script ) )
			{
				_charge.Cancel( now );
				StopChargeSound();
				return;
			}
			FireCharged( script, now );
			return;
		}
		if ( NextPrimaryFire > 0f || now < _charge.ReadyAt || !CanChargeFire( script ) ) return;
		if ( _charge.Begin( profile, now ) )
		{
			_chargeSoundOn = true;
			BroadcastChargeSound( true );
		}
	}

	void FireCharged( WeaponScriptData script, double now )
	{
		StopChargeSound();
		PrimaryAttack();
		var interval = UsesBurstFire && Burst is { Rounds: > 1 } burst ? burst.Cycle : (script.CycleTime ?? 0.5f);
		_charge.AcceptedShot( now, interval );
		DelayPrimaryFire( interval );
	}

	void CancelCharge()
	{
		if ( _charge.Charging || _charge.FiredOnPress || _charge.InitialFraction > 0f ) _charge.Cancel( Time.NowDouble );
		if ( _chargeSoundOn ) StopChargeSound();
	}

	void StopChargeSound()
	{
		if ( !_chargeSoundOn ) return;
		_chargeSoundOn = false;
		BroadcastChargeSound( false );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void BroadcastChargeSound( bool start )
	{
		if ( !start )
		{
			_chargeSound?.Stop();
			_chargeSound = null;
			return;
		}
		if ( Script is not { } script ) return;
		var local = Rpc.Caller == Connection.Local;
		var key = local ? script.ChargeSound1p : script.ChargeSound3p;
		if ( string.IsNullOrEmpty( key ) ) key = local ? script.ChargeSound3p : script.ChargeSound1p;
		if ( string.IsNullOrEmpty( key ) ) return;
		_chargeSound?.Stop();
		_chargeSound = MilesPlayer.Play( key, GameObject, world: !local );
	}

	// -- L-STAR heat ----------------------------------------------------------------------------------------------------

	static WeaponHeatProfile HeatProfileOf( WeaponScriptData script )
	{
		if ( script?.OnWeaponPrimaryAttack?.Equals( "OnWeaponPrimaryAttack_weapon_lstar", StringComparison.OrdinalIgnoreCase ) != true )
			return default;
		return new WeaponHeatProfile
		{
			Enabled = true,
			RefillRate = script.RegenRate > 0 ? script.RegenRate : 9f,
			RefillDelay = Math.Max( 0f, script.RegenDelay ),
			CooldownSeconds = Math.Max( 0f, script.CooldownTime ),
			FireDuration = Math.Max( 0f, script.FireDuration )
		};
	}

	bool IsHeatFiringRun => Networking.IsHost ? _heat.FiringRun : _ownerHeatFiring;

	void RegisterHeatRecovery( WeaponScriptData script )
	{
		if ( Networking.IsHost && HeatProfileOf( script ).Valid )
			Scene?.GetSystem<R2HeatRecoverySystem>()?.Register( this );
	}

	void OnHostHeatShot( WeaponScriptData script )
	{
		if ( !Networking.IsHost || !HeatProfileOf( script ).Valid ) return;
		_heat.AcceptedShot( Time.NowDouble );
	}

	void StopHeatRun( WeaponScriptData script )
	{
		if ( !HeatProfileOf( script ).Valid ) return;
		var wasFiring = _ownerHeatFiring;
		_ownerHeatFiring = false;
		if ( Networking.IsHost ) StopHostHeatRun( script );
		else if ( wasFiring && LocalPlayer ) RequestStopHeatRun();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestStopHeatRun()
	{
		if ( !IsAuthorizedCaller() ) return;
		StopHostHeatRun( Script );
	}

	void StopHostHeatRun( WeaponScriptData script )
	{
		if ( !Networking.IsHost || script is null || HeatProfileOf( script ) is not { Valid: true } profile ) return;
		if ( !_heat.Stop( profile, Clip1, Time.NowDouble ) ) return;
		HeatVentUntil = _heat.VentUntil;
	}

	internal void TickHostHeat( WeaponScriptData script )
	{
		if ( !Networking.IsHost || script is null || HeatProfileOf( script ) is not { Valid: true } profile ) return;
		var now = Time.NowDouble;
		if ( _lastHeatTick == now ) return;
		_lastHeatTick = now;
		if ( !IsHeld || !Active || !IsActive || IsReloading ) StopHostHeatRun( script );
		else if ( LocalPlayer && !Input.Down( "attack1" ) ) StopHostHeatRun( script );
		else if ( !LocalPlayer && _heat.FiringRun && now - _heat.LastShot > Math.Max( PrimaryDelay, 0.05f ) * 1.5f + 0.1 ) StopHostHeatRun( script );
		if ( IsHeld ) Clip1 = _heat.Recover( profile, Clip1, ClipMaxSize, IsReloading, now, Time.Delta );
		TryHeatReload();
	}

	void TryHeatReload()
	{
		if ( !IsHeld || !Active || !IsActive || IsDeploying || IsReloading || !_heat.HasFired || Clip1 > 0 ) return;
		if ( Time.NowDouble == _lastHeatReload ) return;
		_lastHeatReload = Time.NowDouble;
		Reload();
	}

	// -- Devotion spin-up -----------------------------------------------------------------------------------------------

	WeaponSpinUpProfile SpinUpProfileOf( WeaponScriptData script )
	{
		if ( script is not { FireRateMax: > 0 } || script.CycleTime is not { } cycle || cycle <= 0 ) return default;
		return new WeaponSpinUpProfile
		{
			BaseRate = script.BaseFireRate > 0 ? script.BaseFireRate : 1f / cycle,
			MaximumRate = script.FireRateMax,
			SpeedupSeconds = script.FireRateSpeedup,
			CooldownSeconds = script.FireRateCooldown,
			UseAds = script.FireRateUseAds
		};
	}

	void UpdateSpinUp( WeaponScriptData script )
	{
		if ( SpinUpProfileOf( script ) is not { Enabled: true } profile || script.CycleTime is not { } cycle ) return;
		if ( LocalPlayer )
		{
			var now = Time.NowDouble;
			float fraction;
			if ( profile.UseAds )
			{
				fraction = Math.Clamp( Aim, 0f, 1f );
			}
			else
			{
				var firing = IsActive && !IsReloading && !IsDeploying && !BlockedByParkour && Input.Down( "attack1" ) && HasPrimaryAmmo();
				if ( firing ) _spinState.Start( profile, now );
				else _spinState.Stop( profile, now );
				fraction = Math.Clamp( _spinState.Fraction( profile, now ), 0f, 1f );
			}
			SpinUpFraction = fraction;
			PrimaryDelay = profile.Interval( fraction, cycle );
			return;
		}
		var synced = float.IsFinite( SpinUpFraction ) ? Math.Clamp( SpinUpFraction, 0f, 1f ) : 0f;
		PrimaryDelay = profile.Interval( synced, cycle );
	}

	void StopSpinUp()
	{
		if ( Script is not { } script || SpinUpProfileOf( script ) is not { Enabled: true } profile ) return;
		_spinState.Stop( profile, Time.NowDouble );
		if ( LocalPlayer ) SpinUpFraction = Math.Clamp( profile.UseAds ? Aim : _spinState.Fraction( profile, Time.NowDouble ), 0f, 1f );
	}

	// -- Kraber rechamber -----------------------------------------------------------------------------------------------

	WeaponRechamberProfile RechamberProfileOf( WeaponScriptData script )
	{
		if ( script is not { RechamberTime: > 0 } ) return default;
		var model = (WeaponModel as ViewModel)?.Renderer?.Model ?? Setup.ViewModel;
		if ( model is { IsError: false } )
		{
			var sequences = ModelSequences.Of( model );
			var clipName = WeaponViewModel.FindRechamberClip( sequences, ads: false );
			var sequence = sequences.Get( clipName );
			var duration = WeaponClips.Duration( model, clipName );
			if ( sequence is not null && duration > 0f && float.IsFinite( duration ) )
			{
				float EventSeconds( string name, int id )
				{
					var item = sequence.Events.FirstOrDefault( e => string.Equals( e.Name, name, StringComparison.OrdinalIgnoreCase )
						|| (string.IsNullOrWhiteSpace( e.Name ) && e.Id == id) );
					return item is not null && float.IsFinite( item.Cycle ) && item.Cycle is >= 0f and <= 1f ? duration * item.Cycle : 0f;
				}
				var bolt = EventSeconds( "AE_WPN_RECHAMBER", 77 );
				var ready = EventSeconds( "AE_WPN_READYTOFIRE", 76 );
				return new WeaponRechamberProfile
				{
					AnimationSeconds = duration,
					BoltSeconds = bolt > 0f ? bolt : duration,
					ReadySeconds = ready
				};
			}
		}
		return new WeaponRechamberProfile { BoltSeconds = script.RechamberTime, ReadySeconds = script.RechamberTime };
	}

	bool RechamberPending => Script is { RechamberTime: > 0 } && _rechamber.Pending;

	void TickRechamber( WeaponScriptData script )
	{
		if ( script is not { RechamberTime: > 0 } ) return;
		var now = Time.NowDouble;
		if ( _lastRechamberTick == now ) return;
		_lastRechamberTick = now;
		var canAnimate = IsHeld && IsActive && !IsReloading && !IsDeploying;
		_rechamber = _rechamber.Tick( now, canAnimate );
		if ( !canAnimate || !_rechamber.Active || _rechamber.Serial == _playedRechamberSerial ) return;
		_playedRechamberSerial = _rechamber.Serial;
		if ( WeaponModel is ViewModel view && (view is not WeaponViewModel weaponView || !weaponView.TryPlayRechamber( Aim >= 0.5f )) )
			view.PlayBolt();
	}

	internal override float ThrowClipRate( string clip )
	{
		if ( _rechamber.Active && _rechamber.AnimationDuration > 0f
			&& WeaponModel is WeaponViewModel vm && vm.IsRechamberClip( clip ) && vm.Renderer?.Model is { IsError: false } model )
		{
			var clipDuration = WeaponClips.Duration( model, clip );
			if ( clipDuration > 0f && float.IsFinite( clipDuration ) )
				return Math.Clamp( clipDuration / _rechamber.AnimationDuration, 0.1f, WeaponRechamberProfile.MaxPlaybackRate );
		}
		return base.ThrowClipRate( clip );
	}

	internal override string ViewTransition( WeaponClips clips, string current, AnimationPlayer player, bool reloading )
	{
		if ( !reloading && !_rechamber.Active && WeaponModel is WeaponViewModel vm && vm.IsRechamberClip( current ) )
			return clips.Idle;
		return base.ViewTransition( clips, current, player, reloading );
	}

	// -- Archer lock-on -------------------------------------------------------------------------------------------------

	void ClearArcherLock()
	{
		_archerTarget = null;
		_archerLockProgress = 0f;
		_archerLocked = false;
	}

	void UpdateArcherLock( WeaponScriptData script )
	{
		if ( NpcControlled || ProjectileBehaviorOf( script ) != WeaponProjectileBehavior.HomingTitan )
		{
			if ( _archerLocked || _archerLockProgress > 0f || _archerTarget.IsValid() ) ClearArcherLock();
			return;
		}
		var aiming = _zoom >= 1f && _aiming && !IsReloading && !IsDeploying && !BlockedByParkour;
		if ( !aiming || Scene.Camera is not { } camera )
		{
			_archerLocked = false;
			_archerLockProgress = Math.Max( 0f, _archerLockProgress - Time.Delta * 4f );
			if ( _archerLockProgress <= 0f ) _archerTarget = null;
			return;
		}
		var best = FindArcherTarget( camera.WorldPosition, camera.WorldRotation.Forward );
		if ( best != _archerTarget )
		{
			_archerTarget = best;
			_archerLockProgress = 0f;
		}
		if ( _archerTarget.IsValid() ) _archerLockProgress = Math.Min( 1f, _archerLockProgress + Time.Delta / ArcherLockSeconds );
		_archerLocked = _archerTarget.IsValid() && _archerLockProgress >= 1f;
	}

	GameObject FindArcherTarget( Vector3 eye, Vector3 forward )
	{
		GameObject best = null;
		var bestScore = float.MaxValue;
		var attacker = ProjectileAttackerRoot;
		foreach ( var titan in Scene.GetAllComponents<Titan>() ) Consider( titan.GameObject );
		foreach ( var heavy in Scene.GetAllComponents<HeavyArmor>() ) Consider( heavy.GameObject );
		return best;

		void Consider( GameObject root )
		{
			if ( root is null || !root.IsValid() || !Owner.IsValid() || root == Owner.GameObject.Root ) return;
			if ( root.GetComponent<BaseNpc>() is { Health: <= 0 } ) return;
			if ( !R2Projectile.IsHostileTarget( root, attacker ) ) return;
			var center = R2Projectile.TargetCenter( root );
			var to = center - eye;
			var distance = to.Length;
			if ( distance < 1f || distance > ArcherLockRange ) return;
			var dot = Vector3.Dot( to / distance, forward );
			if ( dot < ArcherLockCosine ) return;
			var sight = Scene.Trace.Ray( eye, center ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "ragdoll", "projectile" ).Run();
			if ( sight.Hit && sight.GameObject?.Root != root
				&& (sight.GameObject?.Components.GetInAncestorsOrSelf<Component.IDamageable>() as Component)?.GameObject?.Root != root ) return;
			var score = distance * (2f - dot);
			if ( score >= bestScore ) return;
			bestScore = score;
			best = root;
		}
	}

	// -- Shooting gates -------------------------------------------------------------------------------------------------

	bool RequiresFullAds( WeaponScriptData script ) => !NpcControlled && (script.RequireFullAdsToFire || script.AttackPressesAds);

	bool CanFireHeat( WeaponScriptData script )
	{
		if ( HeatVenting ) return false;
		var minimum = IsHeatFiringRun ? script.AmmoPerShot : Math.Max( script.AmmoPerShot, script.AmmoMinToFire );
		return Clip1 >= minimum;
	}

	protected override bool WantsPrimaryAttack()
	{
		if ( BlockedByParkour ) return false;
		if ( Script is { } script )
		{
			if ( script.ChargeTime > 0 && !NpcControlled ) return false;
			if ( RequiresFullAds( script ) )
			{
				if ( _zoom < 1f ) return false;
				if ( ProjectileBehaviorOf( script ) == WeaponProjectileBehavior.HomingTitan && !_archerLocked ) return false;
			}
			if ( RechamberPending ) return false;
			if ( HeatProfileOf( script ).Valid && HeatVenting ) return false;
		}
		return base.WantsPrimaryAttack();
	}

	public override bool CanPrimaryAttack()
	{
		if ( !base.CanPrimaryAttack() || BlockedByParkour ) return false;
		if ( Script is not { } script ) return true;
		if ( script.ChargeTime > 0 && !NpcControlled ) return false;
		if ( RechamberPending ) return false;
		if ( RequiresFullAds( script ) )
		{
			if ( _zoom < 1f ) return false;
			if ( ProjectileBehaviorOf( script ) == WeaponProjectileBehavior.HomingTitan && !_archerLocked ) return false;
		}
		if ( UsesPrimaryClip && IsHeld )
		{
			if ( HeatProfileOf( script ).Valid ) return CanFireHeat( script );
			if ( Clip1 < Math.Max( script.AmmoPerShot, script.AmmoMinToFire ) ) return false;
		}
		return true;
	}

	public override void PrimaryAttack()
	{
		if ( BlockedByParkour ) return;
		var script = Script;
		if ( script is not null )
		{
			if ( RequiresFullAds( script ) )
			{
				if ( _zoom < 1f ) return;
				if ( ProjectileBehaviorOf( script ) == WeaponProjectileBehavior.HomingTitan && !_archerLocked ) return;
			}
			if ( RechamberPending ) return;
			if ( HeatProfileOf( script ).Valid && !CanFireHeat( script ) ) return;
			if ( LocalPlayer && SpinUpProfileOf( script ) is { Enabled: true } spin && script.CycleTime is { } cycle )
			{
				var now = Time.NowDouble;
				if ( !spin.UseAds ) _spinState.Start( spin, now );
				var fraction = Math.Clamp( spin.UseAds ? Aim : _spinState.Fraction( spin, now ), 0f, 1f );
				SpinUpFraction = fraction;
				PrimaryDelay = spin.Interval( fraction, cycle );
				SetNextPrimaryFire( PrimaryDelay );
			}
		}
		var beforeClip = Clip1;
		var beforeReserve = Ammo1;
		base.PrimaryAttack();
		if ( script is null ) return;
		var fired = UsesPrimaryClip ? Clip1 < beforeClip : (!UsesAmmo || Ammo1 < beforeReserve);
		if ( fired && HeatProfileOf( script ).Valid )
		{
			_ownerHeatFiring = true;
			_heat.HasFired = true;
			if ( Networking.IsHost ) _heat.AcceptedShot( Time.NowDouble );
		}
		if ( fired && (!UsesPrimaryClip || Clip1 > 0) && !PrimaryAutomatic && !UsesBurstFire && script.RechamberTime > 0 )
		{
			var fireInterval = script.BaseFireRate > 0 ? 1f / script.BaseFireRate : 0.1f;
			_rechamber = _rechamber.Shot( Time.NowDouble, fireInterval, script.RechamberTime, true, RechamberProfileOf( script ) );
		}
	}

	(float Walk, float Run, float Ducked)? _speeds;
	PlayerController _slowed;

	static bool ExternalMovement( PlayerController player ) =>
		player.GetComponent<PilotParkour>() is { IsParkourActive: true }
		|| player.GetComponent<TitanPilot>() is { IsPilotFree: false };

	static bool TitanBodyActive( PlayerController player ) =>
		player.IsValid() && (player.GameObject.Tags.Has( "titan" ) || player.GetComponent<TitanPilot>() is { State: TitanPilot.States.Titan });

	void RestoreMoveSpeed()
	{
		if ( _speeds is { } speeds && _slowed.IsValid() && !TitanBodyActive( _slowed ) )
			(_slowed.WalkSpeed, _slowed.RunSpeed, _slowed.DuckedSpeed) = speeds;
		_speeds = null;
		_slowed = null;
	}

	/// <summary>ads_move_speed_scale slows the player while aimed; their own speeds come back when the aim does.</summary>
	void SetMoveSpeed( float scale )
	{
		var player = Owner;
		if ( !player.IsValid() || scale >= 1 || ExternalMovement( player ) )
		{
			RestoreMoveSpeed();
			return;
		}
		if ( _speeds is null || _slowed != player )
		{
			RestoreMoveSpeed();
			_slowed = player;
			_speeds = (player.WalkSpeed, player.RunSpeed, player.DuckedSpeed);
		}
		var (walk, run, ducked) = _speeds.Value;
		(player.WalkSpeed, player.RunSpeed, player.DuckedSpeed) = (walk * scale, run * scale, ducked * scale);
	}

	readonly ViewModelSway _sway = new();
	global::Transform _swayOffset = global::Transform.Zero;
	float _swayFrame = -1;

	/// <summary>Titanfall's guns sway and bob by their own scripts (<see cref="ViewModelSway"/>) in place of the shared motion.</summary>
	internal override ViewModelMotion.Settings MotionSettings => Script?.Sway is null ? base.MotionSettings : base.MotionSettings with { BobCycle = 0, SwayDelay = 0 };

	internal override global::Transform ViewModelOffset( ViewModel model )
	{
		var player = Owner;
		if ( !player.IsValid() ) return global::Transform.Zero;
		var script = Script;
		global::Transform offset = global::Transform.Zero;
		if ( script is { Sway: { } hip, SwayZoomed: { } zoomed } && model.Renderer is { } renderer )
		{
			if ( _swayFrame == Time.Now ) offset = _swayOffset;
			else
			{
				_swayFrame = Time.Now;
				var dt = Time.Delta;
				var zoom = Aim;
				_sway.Update( hip, zoomed, script.SwayEnableZoomed, dt, player.Velocity, player.EyeAngles, player.IsOnGround, zoom );
				global::Transform? Attachment( string name ) => string.IsNullOrEmpty( name ) || renderer.GetAttachment( name ) is not { } world ? null : model.WorldTransform.ToLocal( world );
				var pivot = _sway.Pivot( hip, zoomed, zoom > 0 && script.SwayEnableZoomed, dt, Attachment( hip.Attach ), Attachment( zoomed.Attach ) );
				_swayOffset = _sway.Offset( pivot );
				offset = _swayOffset;
			}
		}
		if ( script is not null )
			offset.Position += Vector3.Lerp( script.ViewModelOffsetHip, script.ViewModelOffsetAds, Aim );
		// A crouched pilot's gun sits lower in the view; aim suppresses it through PilotDuckViewState.Offset.
		var duck = ActiveParkour is { } parkour ? parkour.ViewPoseState.DuckFraction : _crouch;
		offset.Position += Vector3.Up * PilotDuckViewState.Offset( DuckViewModelOffset, duck, Aim );
		if ( model is WeaponViewModel weaponView )
		{
			var parkourPose = weaponView.ComputeProceduralOffset( Aim );
			offset.Position += offset.Rotation * parkourPose.Position;
			offset.Rotation *= parkourPose.Rotation;
		}
		return offset;
	}

	(bool Crouched, bool Air, bool Moving, bool Sprinting) Stance()
	{
		var player = Owner;
		if ( !player.IsValid() ) return default;
		var moving = player.Velocity.WithZ( 0 ).Length > 40;
		if ( ActiveParkour is { } parkour )
		{
			var pose = parkour.ViewPoseState;
			return (pose.IsDucking || pose.DuckFraction > 0.5f, !pose.IsOnGround, moving, pose.IsSprinting);
		}
		// The player's walk is Titanfall's run, their run its sprint, which only goes forward and on the ground.
		var running = player.RunByDefault != Input.Down( player.AltMoveButton );
		var sprinting = moving && running && player.IsOnGround && !player.IsDucking && Input.AnalogMove.x > 0;
		return (player.IsDucking, !player.IsOnGround, moving, sprinting);
	}

	float StanceSpread( WeaponScriptData script )
	{
		if ( ActiveParkour is { ViewPoseState.IsWallrunning: true } )
			return MathX.Lerp( script.SpreadWallrunning, script.Spreads.AirAds, _zoom );
		var (crouched, air, moving, sprinting) = Stance();
		var spread = script.Spreads.At( crouched, air, _zoom );
		if ( !crouched && !air && moving )
			spread = MathX.Lerp( sprinting ? script.SpreadSprint : script.SpreadRun, script.Spreads.StandAds, _zoom );
		return spread;
	}

	float Kick => NpcControlled ? 0 : Math.Max( 0, _kick - Math.Max( 0, _sinceKick - SpreadDecayDelay ) * SpreadDecayRate );

	/// <summary>
	/// Players fire the stance's cone plus the shots' kick; NPCs fire the base cone at their proficiency's scale. Script data
	/// read before these keys were (a hotloaded editor's, until it remounts) has no crosshair and keeps the base cone too.
	/// </summary>
	public override Vector2 CurrentSpread => NpcControlled || !HasOwner || Script is not { Crosshair: not null } || _spread < 0
		? base.CurrentSpread : new Vector2( _spread + Kick );

	/// <summary>The Double Take spends two rounds a shot and needs both.</summary>
	public override bool HasPrimaryAmmo() => base.HasPrimaryAmmo() && (!IsHeld || (UsesPrimaryClip ? Clip1 >= (Script?.AmmoPerShot ?? 1) : !UsesAmmo || Ammo1 >= (Script?.AmmoPerShot ?? 1)));

	float _regen;
	/// <summary>Since this peer last saw the gun fire: every peer plays each shot's effects, so the host times a client's gun too.</summary>
	TimeSince _sinceFired;

	/// <summary>regen_ammo_refill_*: the L-STAR's clip refills once it rests, unless it burned out empty and needs its lens changed.</summary>
	void Regenerate( WeaponScriptData script )
	{
		if ( script.RegenRate <= 0 || HeatProfileOf( script ).Valid || !Networking.IsHost || !UsesPrimaryClip || Clip1 <= 0 || Clip1 >= ClipMaxSize
			|| IsReloading || _sinceFired < script.RegenDelay )
		{
			_regen = 0;
			return;
		}
		_regen += script.RegenRate * Time.Delta;
		var rounds = (int)_regen;
		if ( rounds <= 0 ) return;
		_regen -= rounds;
		Clip1 = Math.Min( ClipMaxSize, Clip1 + rounds );
	}

	internal override bool ShouldPlayIdle => !UsesPrimaryClip || IncrementalReloading || !(Input.Down( "attack1" ) || Input.Down( "reload" ));

	protected override void Think()
	{
		if ( Script is { } script )
		{
			UpdateSpinUp( script );
			if ( LocalPlayer && HeatProfileOf( script ).Valid )
			{
				if ( !Input.Down( "attack1" ) || !IsActive || IsReloading ) StopHeatRun( script );
				TryHeatReload();
			}
			if ( script.SmartAmmo is not null ) PullSmartTrigger( script );
		}
		base.Think();
	}

	static WeaponProjectileBehavior ProjectileBehaviorOf( WeaponScriptData script ) => script?.ClassName?.ToLowerInvariant() switch
	{
		"mp_weapon_epg" or "mp_weapon_smr" or "mp_weapon_pulse_lmg" => WeaponProjectileBehavior.Explosive,
		"mp_weapon_softball" => WeaponProjectileBehavior.StickyGrenade,
		"mp_weapon_mgl" => WeaponProjectileBehavior.MagneticAntiTitan,
		"mp_weapon_rocket_launcher" => WeaponProjectileBehavior.HomingTitan,
		"mp_weapon_arc_launcher" => WeaponProjectileBehavior.ArcZap,
		_ => WeaponProjectileBehavior.Standard
	};

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var script = Script;
		if ( script is { AmmoPerShot: > 1 } && IsHeld && UsesPrimaryClip && Clip1 > 0 )
			TakePrimaryAmmo( Math.Min( script.AmmoPerShot - 1, Clip1 ) );

		SceneTraceResult[] hits;
		var behavior = ProjectileBehaviorOf( script );
		if ( script is not null && behavior != WeaponProjectileBehavior.Standard )
		{
			FireProjectiles( script, behavior, count, spread );
			hits = new SceneTraceResult[count];
		}
		else if ( script is { Blasts: > 0 } ) hits = Blast( script, spread );
		else if ( script is { BoltSpeed: > 0 } )
		{
			FireBolts( script, count, spread );
			// No hit yet: the shot's effects are its muzzle flash and sound, the bolts make their own impacts.
			hits = new SceneTraceResult[count];
		}
		else hits = SmartShot() ?? Bullets( count, spread );

		if ( !NpcControlled && HasOwner && script is not null )
		{
			var (crouched, air, _, _) = Stance();
			_kick = Math.Min( script.SpreadMaxKicks.At( crouched, air, _zoom ), Kick + script.SpreadKicks.At( crouched, air, _zoom ) );
			_sinceKick = 0;
			KickView( script );
		}
		return hits;
	}

	float Headshot( in SceneTraceResult hit ) => hit.Hitbox?.Tags?.Has( DamageTags.Headshot ) == true && Script is { HeadshotScale: > 0 } script ? script.HeadshotScale : 1;

	SceneTraceResult[] Bullets( int count, Vector2 spread )
	{
		var hits = new SceneTraceResult[count];
		var aim = AimRay;
		for ( var i = 0; i < count; i++ )
		{
			var ray = aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) };
			var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
			hits[i] = hit;
			if ( hit.Hit )
				ShootBullet( hit, Ballistics.Damage * Falloff( hit.Distance ) * Headshot( hit ), Ballistics.Force );
		}
		return hits;
	}

	/// <summary>
	/// ShotgunBlast: every target with a hitbox in a cone of half the spread (a tenth wider to find them), out to the far damage
	/// distance, takes one blast at its distance, the closest first, up to eight; one seen only by its body's centre counts as
	/// 130 units further. The blasts left over fly as tracers.
	/// </summary>
	SceneTraceResult[] Blast( WeaponScriptData script, Vector2 spread )
	{
		var aim = AimRay;
		var cone = spread.x * 0.5f * 1.1f;
		var range = Math.Max( FarDistance, VeryFarDistance ) is > 0 and var far ? far : Ballistics.Range;
		var shooter = AimIgnoreRoot?.Root;
		var found = new List<(SceneTraceResult Hit, float Distance)>();
		var targets = Scene.FindInPhysics( new Sphere( aim.Position, range ) )
			.Select( x => x.Components.GetInAncestorsOrSelf<Component.IDamageable>() as Component )
			.Where( x => x.IsValid() && x.GameObject.Root != shooter )
			.Select( x => x.GameObject ).Distinct();
		foreach ( var target in targets )
		{
			var bounds = target.GetBounds();
			var along = Math.Max( 0, Vector3.Dot( bounds.Center - aim.Position, aim.Forward ) );
			var nearest = bounds.ClosestPoint( aim.Position + aim.Forward * along );
			if ( Degrees( aim.Forward, nearest - aim.Position ) > cone ) continue;
			foreach ( var (point, penalty) in new[] { (nearest, 0f), (bounds.Center, 130f) } )
			{
				var to = point - aim.Position;
				var hit = BulletTrace( new Ray( aim.Position, to.Normal ), to.Length + 16, 0 ).Run();
				if ( !hit.Hit || !hit.GameObject.IsValid() || !hit.GameObject.IsDescendant( target ) && hit.GameObject != target ) continue;
				found.Add( (hit, hit.Distance + penalty) );
				break;
			}
		}

		var hits = new List<SceneTraceResult>();
		foreach ( var (hit, distance) in found.OrderBy( x => x.Distance ).Take( script.Blasts ) )
		{
			ShootBullet( hit, Ballistics.Damage * Falloff( distance ) * Headshot( hit ), Ballistics.Force );
			hits.Add( hit );
		}
		for ( var i = hits.Count; i < Math.Min( script.Blasts, 16 ); i++ )
			hits.Add( BulletTrace( aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) }, Ballistics.Range, 0 ).Run() );
		return [.. hits];
	}

	static float Degrees( Vector3 a, Vector3 b ) => b.IsNearlyZero() ? 0 : MathF.Acos( Math.Clamp( Vector3.Dot( a.Normal, b.Normal ), -1, 1 ) ).RadianToDegree();

	/// <summary>
	/// FireWeaponBolt along the spread aim; a fan offsets each bolt up and right by its spreadFrac, which narrows as the gun is
	/// aimed. Bolts start at the eye, as the game's do, and their trail at the muzzle.
	/// </summary>
	void FireBolts( WeaponScriptData script, int count, Vector2 spread )
	{
		var aim = AimRay;
		var direction = aim.Forward.WithAimCone( spread.x, spread.y );
		var basis = Rotation.LookAt( direction );
		var zoom = NpcControlled ? script.NpcZoomFraction : _zoom;
		var fraction = MathX.Lerp( script.BoltSpreadFraction.x, script.BoltSpreadFraction.y, zoom );
		var velocities = new Vector3[count];
		var lifetimes = new float[count];
		for ( var i = 0; i < count; i++ )
		{
			var offset = i < script.BoltOffsets.Length ? script.BoltOffsets[i] : Vector2.Zero;
			velocities[i] = (direction + basis.Up * offset.x * fraction + basis.Right * offset.y * fraction).Normal * script.BoltSpeed;
			lifetimes[i] = script.BoltLifetime.x > 0 ? Random.Shared.Float( script.BoltLifetime.x, script.BoltLifetime.y ) : Bolt.MaxLifetime;
			if ( !NpcControlled && zoom > 0.8f ) lifetimes[i] *= 1.25f;
		}
		SpawnBolts( aim.Position, velocities, lifetimes );
	}

	/// <summary>
	/// Every peer flies the volley's bolts, trailing from the gun as it sees it, and plays their impacts. Only the shooter's own
	/// bolts deal damage: an owner claims its hits to the host as bullets do, and the host deals an NPC's.
	/// </summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SpawnBolts( Vector3 start, Vector3[] velocities, float[] lifetimes )
	{
		if ( Script is not { } script || velocities is null || lifetimes is null ) return;
		if ( Networking.IsHost ) OnHostHeatShot( script );
		var shooter = Rpc.Caller == Connection.Local;
		var muzzle = WeaponModel.IsValid() ? WeaponModel.GetTracerOrigin().Position : start;
		var color = script.BoltTrail switch
		{
			{ } trail when trail.Contains( "lstar", StringComparison.OrdinalIgnoreCase ) => new Color( 1, 0.3f, 0.15f ),
			{ } trail when trail.Contains( "mastiff", StringComparison.OrdinalIgnoreCase ) => new Color( 1, 0.55f, 0.2f ),
			{ } trail when trail.Contains( "doubletake", StringComparison.OrdinalIgnoreCase ) => new Color( 0.65f, 0.8f, 1 ),
			_ => new Color( 1, 0.9f, 0.7f ),
		};
		var scriptTrail = !Application.IsDedicatedServer && !NpcControlled && !string.IsNullOrWhiteSpace( script.ScriptTrailEffect )
			? MountedEffects.Prefab( script.ScriptTrailEffect, "r2" ) : null;
		for ( var i = 0; i < Math.Min( velocities.Length, lifetimes.Length ); i++ )
		{
			var go = new GameObject( true, "Titanfall bolt" ) { NetworkMode = NetworkMode.Never };
			go.WorldPosition = start;
			var bolt = go.AddComponent<Bolt>();
			bolt.Weapon = this;
			bolt.Shooter = shooter;
			bolt.Velocity = velocities[i];
			bolt.GravityScale = script.BoltGravity;
			bolt.Lifetime = lifetimes[i];
			bolt.HitSize = script.BoltHitSize;
			bolt.TrailStart = muzzle;
			bolt.Color = color;
			bolt.Trail = script.BoltTrail;
			bolt.ReducedEffects = Array.IndexOf( script.BoltReduced, i ) >= 0;
			if ( scriptTrail is not null && !bolt.ReducedEffects )
			{
				var extra = scriptTrail.Clone( new CloneConfig { Parent = go, StartEnabled = false } );
				extra.NetworkMode = NetworkMode.Never;
				extra.Enabled = true;
			}
		}
	}

	/// <summary>A bolt's segment: the world and hitboxes along it, and characters' hitboxes within its grown hit size.</summary>
	internal SceneTraceResult TraceBolt( Vector3 start, Vector3 end, float size )
	{
		var to = end - start;
		var ray = new Ray( start, to.Normal );
		var hit = BulletTrace( ray, to.Length, 0 ).Run();
		if ( size <= 0 ) return hit;
		var near = BulletTrace( ray, hit.Hit ? hit.Distance : to.Length, size ).Run();
		return near.Hit && near.Hitbox is not null ? near : hit;
	}

	/// <summary>The bolt's damage at the distance it flew, as CalcWeaponDamage gives it (the shooter's bolt only), and its impact.</summary>
	internal void BoltHit( SceneTraceResult hit, float distance, bool shooter )
	{
		if ( shooter ) ShootBullet( hit, Ballistics.Damage * Falloff( distance ) * Headshot( hit ), Ballistics.Force );
		OnShootImpact( new ShotEffect( hit.EndPosition, true, hit.Normal, hit.GameObject, ImpactSurface( hit ), hit.StartPosition ) );
	}

	// -- Grenadier / anti-titan projectiles -----------------------------------------------------------------------------

	static float DefaultProjectileSpeed( WeaponProjectileBehavior behavior, WeaponScriptData script ) => behavior switch
	{
		WeaponProjectileBehavior.Explosive when script.ClassName?.Equals( "mp_weapon_pulse_lmg", StringComparison.OrdinalIgnoreCase ) == true => 3500f,
		WeaponProjectileBehavior.StickyGrenade => 2500f,
		WeaponProjectileBehavior.MagneticAntiTitan => 1200f,
		WeaponProjectileBehavior.HomingTitan => 1350f,
		WeaponProjectileBehavior.ArcZap => 550f,
		_ => 2000f
	};

	static float DefaultProjectileLifetime( WeaponProjectileBehavior behavior ) => behavior == WeaponProjectileBehavior.StickyGrenade ? 8f : 6f;

	static Color ProjectileTint( WeaponProjectileBehavior behavior, WeaponScriptData script ) => behavior switch
	{
		WeaponProjectileBehavior.Explosive when script.ClassName?.Equals( "mp_weapon_epg", StringComparison.OrdinalIgnoreCase ) == true => new Color( 0.25f, 0.65f, 1f ),
		WeaponProjectileBehavior.Explosive when script.ClassName?.Equals( "mp_weapon_pulse_lmg", StringComparison.OrdinalIgnoreCase ) == true => new Color( 0.3f, 0.78f, 1f ),
		WeaponProjectileBehavior.Explosive => new Color( 1f, 0.55f, 0.25f ),
		WeaponProjectileBehavior.StickyGrenade => new Color( 1f, 0.6f, 0.2f ),
		WeaponProjectileBehavior.MagneticAntiTitan => new Color( 1f, 0.65f, 0.2f ),
		WeaponProjectileBehavior.HomingTitan => new Color( 1f, 0.45f, 0.15f ),
		WeaponProjectileBehavior.ArcZap => new Color( 0.35f, 0.78f, 1f ),
		_ => Color.White
	};

	void FireProjectiles( WeaponScriptData script, WeaponProjectileBehavior behavior, int count, Vector2 spread )
	{
		var aim = AimRay;
		var start = aim.Position;
		var target = behavior == WeaponProjectileBehavior.HomingTitan && _archerLocked && _archerTarget.IsValid() ? _archerTarget : null;
		var speed = script.BoltSpeed > 0 ? script.BoltSpeed : DefaultProjectileSpeed( behavior, script );
		for ( var i = 0; i < Math.Max( 1, count ); i++ )
		{
			var direction = aim.Forward.WithAimCone( spread.x, spread.y );
			if ( target is not null )
			{
				var to = R2Projectile.TargetCenter( target ) - start;
				if ( to.LengthSquared > 1f ) direction = to.Normal;
			}
			else if ( script.ProjectilePitchOffset != 0f )
			{
				var angles = Rotation.LookAt( direction ).Angles();
				angles.pitch = Math.Clamp( angles.pitch - script.ProjectilePitchOffset, -89f, 89f );
				direction = angles.ToRotation().Forward;
			}
			var lifetime = script.ProjectileLifetime > 0f ? script.ProjectileLifetime
				: script.BoltLifetime.x > 0f ? Random.Shared.Float( script.BoltLifetime.x, script.BoltLifetime.y )
				: DefaultProjectileLifetime( behavior );
			SpawnProjectile( start, direction * speed, lifetime, (int)behavior, target );
		}
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SpawnProjectile( Vector3 start, Vector3 velocity, float lifetime, int behaviorIndex, GameObject homingTarget )
	{
		if ( Script is not { } script ) return;
		var behavior = (WeaponProjectileBehavior)behaviorIndex;
		var muzzle = WeaponModel.IsValid() ? WeaponModel.GetTracerOrigin().Position : start;
		var go = new GameObject( true, "Titanfall projectile" ) { NetworkMode = NetworkMode.Never };
		go.WorldPosition = start;
		var projectile = go.AddComponent<R2Projectile>();
		projectile.Weapon = this;
		projectile.Shooter = Rpc.Caller == Connection.Local;
		projectile.Behavior = behavior;
		projectile.Velocity = velocity;
		projectile.GravityScale = script.BoltGravity;
		projectile.Lifetime = lifetime;
		projectile.Radius = script.ProjectileRadius > 0 ? script.ProjectileRadius : 2f;
		projectile.Muzzle = muzzle;
		projectile.HomingTarget = behavior == WeaponProjectileBehavior.HomingTitan ? homingTarget : null;
		projectile.Trail = script.BoltTrail;
		projectile.ModelPath = script.ProjectileModel;
		projectile.FlightSound = script.ProjectileFlightSound;
		projectile.Tint = ProjectileTint( behavior, script );
	}

	internal SceneTraceResult TraceProjectile( Vector3 start, Vector3 end, float radius )
	{
		var to = end - start;
		if ( to.LengthSquared < 0.000001f ) return default;
		return BulletTrace( new Ray( start, to.Normal ), to.Length, radius ).Run();
	}

	internal void ProjectileHit( SceneTraceResult hit, float distance, bool shooter, bool playImpactFx = true )
	{
		if ( shooter ) ShootBullet( hit, Ballistics.Damage * Falloff( distance ) * Headshot( hit ), Ballistics.Force );
		if ( playImpactFx )
			OnShootImpact( new ShotEffect( hit.EndPosition, true, hit.Normal, hit.GameObject, ImpactSurface( hit ), hit.StartPosition ) );
	}

	bool IsAuthorizedCaller()
	{
		if ( !Networking.IsHost ) return false;
		if ( NpcControlled || !Owner.IsValid() ) return Rpc.Caller is null || Rpc.Caller == Connection.Local;
		var expected = Owner.Network?.Owner ?? Network.Owner;
		return expected is null ? Rpc.Caller == Connection.Local : Rpc.Caller == expected;
	}

	internal void ProjectileBlast( Vector3 origin, Vector3 normal, GameObject directHitRoot = null )
	{
		if ( Script is not { ExplosionRadius: > 0f } script || (script.ExplosionDamage <= 0f && script.ExplosionHeavyArmorDamage <= 0f) ) return;
		ProjectileBlastHost( origin, normal, directHitRoot );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ProjectileBlastHost( Vector3 origin, Vector3 normal, GameObject directHitRoot )
	{
		if ( !IsAuthorizedCaller() || Script is not { } script || !origin.IsFinite || !normal.IsFinite ) return;
		var outer = script.ExplosionRadius;
		var inner = Math.Clamp( script.ExplosionInnerRadius, 0f, outer );
		var damage = script.ExplosionDamage;
		var heavyDamage = script.ExplosionHeavyArmorDamage > 0f ? script.ExplosionHeavyArmorDamage : damage;
		var damagesOwner = script.ExplosionDamagesOwner;
		if ( outer <= 0f || (damage <= 0f && heavyDamage <= 0f) ) return;
		var attackerRoot = ProjectileAttackerRoot;
		var directRoot = directHitRoot.IsValid() ? directHitRoot.Root : null;
		var losNormal = normal.LengthSquared > 0.01f ? normal.Normal : Vector3.Up;
		var losOrigin = origin + losNormal * 2f;
		var seen = new HashSet<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, outer ) ) )
		{
			var damageable = obj.GetComponentInParent<Component.IDamageable>();
			if ( damageable is null || (damageable as Component) is not { } victim || !victim.IsValid() ) continue;
			var root = victim.GameObject.Root;
			if ( !seen.Add( root ) ) continue;
			if ( directRoot is not null && root == directRoot ) continue;
			if ( root == attackerRoot && !damagesOwner ) continue;
			if ( root != attackerRoot && !R2Projectile.IsHostileTarget( root, attackerRoot ) ) continue;
			var point = victim.GameObject.GetBounds().ClosestPoint( origin );
			var distance = point.Distance( origin );
			if ( distance >= outer ) continue;
			var falloff = distance <= inner ? 1f : Math.Clamp( 1f - (distance - inner) / Math.Max( outer - inner, 0.001f ), 0f, 1f );
			if ( falloff <= 0f ) continue;
			var trace = Scene.Trace.Ray( losOrigin, point ).WithoutTags( "trigger", "ragdoll", "projectile" );
			if ( root != attackerRoot && attackerRoot.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( attackerRoot );
			var sight = trace.Run();
			if ( sight.Hit && sight.GameObject?.Root != root
				&& (sight.GameObject?.Components.GetInAncestorsOrSelf<Component.IDamageable>() as Component)?.GameObject?.Root != root ) continue;
			var amount = (TitanKits.IsHeavy( root ) ? heavyDamage : damage) * falloff;
			damageable.OnDamage( TitanKits.Info( attackerRoot, amount, point, DamageTags.Explosion ) );
		}
	}

	internal void ProjectileZap( GameObject victimGo, Vector3 origin, Vector3 point )
	{
		ProjectileZapHost( victimGo, origin, point );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ProjectileZapHost( GameObject victimGo, Vector3 origin, Vector3 point )
	{
		if ( !IsAuthorizedCaller() || Script is not { } script || !victimGo.IsValid() || !origin.IsFinite || !point.IsFinite ) return;
		var damageable = victimGo.Components.GetInAncestorsOrSelf<Component.IDamageable>();
		if ( damageable is null || (damageable as Component) is not { } victim || !victim.IsValid() ) return;
		var root = victim.GameObject.Root;
		var attackerRoot = ProjectileAttackerRoot;
		if ( root == attackerRoot || !R2Projectile.IsHostileTarget( root, attackerRoot ) ) return;
		if ( victim.GameObject.GetBounds().ClosestPoint( origin ).Distance( origin ) > R2Projectile.ArcZapRadius + 64f ) return;
		var baseLight = script.PlayerDamage is > 0f and var pd ? pd : script.ExplosionDamage;
		var baseHeavy = script.PlayerDamage is > 0f and var pdh ? pdh * script.TitanArmorScale
			: (script.ExplosionHeavyArmorDamage > 0f ? script.ExplosionHeavyArmorDamage : baseLight);
		var light = baseLight * 0.35f;
		var heavy = baseHeavy * 0.25f;
		damageable.OnDamage( TitanKits.Info( attackerRoot, TitanKits.IsHeavy( root ) ? heavy : light, point, "shock" ) );
	}

	internal void ProjectileExplosionFx( Vector3 origin, Vector3 normal, Surface surface ) =>
		OnShootImpact( new ShotEffect( origin, true, normal, null, surface, origin ) );
}

/// <summary>Host-side ticker that cools and refills holstered/disabled L-STAR firearms in player inventories.</summary>
internal sealed class R2HeatRecoverySystem : GameObjectSystem<R2HeatRecoverySystem>
{
	readonly HashSet<Firearm> _weapons = [];

	public R2HeatRecoverySystem( Scene scene ) : base( scene ) =>
		Listen( Stage.StartUpdate, 0, Tick, nameof( Tick ) );

	internal void Register( Firearm weapon )
	{
		if ( weapon.IsValid() ) _weapons.Add( weapon );
	}

	internal void Unregister( Firearm weapon ) => _weapons.Remove( weapon );

	void Tick()
	{
		if ( !Networking.IsHost || _weapons.Count == 0 ) return;
		foreach ( var weapon in _weapons.ToArray() )
		{
			if ( !weapon.IsValid() || weapon.GameObject.IsDestroyed )
			{
				_weapons.Remove( weapon );
				continue;
			}
			weapon.TickHostHeat( weapon.ScriptData );
		}
	}
}