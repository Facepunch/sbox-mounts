using System;
using System.Linq;
using SithEngine.Sith;

namespace SithEngine;

[Hide]
[Library( "sith_character" )]
public sealed class SithCharacter : Component,
	ICameraModifier,
	PlayerController.IEvents,
	BaseCombatWeapon.IEvents,
	Component.IDamageable.IEvents
{
	private const float UnpossessHoldSeconds = 0.6f;
	private const float UpperFadeInSeconds = 0.08f;
	private const float UpperFadeOutSeconds = 0.20f;
	private const float AimClipBlendSeconds = 0.14f;
	private const float IdleOrbitDegPerSec = 8.0f;
	private const float IdleCameraDistance = 105f;

	[ConVar( "sith_idle_cam_delay" )]
	public static float IdleCameraDelay { get; set; } = 30f;

	public SithCharacterMannequin Mannequin { get; private set; }
	public PlayerController Controller { get; private set; }

	private GameObject _bodyRoot;
	private GameObject _bodyVisual;
	private SkinnedModelRenderer _bodyRenderer;

	// Original Citizen / PlayerController state snapshotted on attach and restored on detach.
	private SkinnedModelRenderer _origRenderer;
	private GameObject _origBodyGo;
	private bool _origUseAnimatorControls;
	private bool _origEnableFootstepSounds;
	private bool _origHideBodyInFirstPerson;
	private bool _origCastShadowsInFirstPerson;
	private float _origWalkSpeed;
	private float _origRunSpeed;
	private float _origDuckedSpeed;
	private float _origJumpSpeed;
	private float _origEyeDistanceFromTop;
	private float? _origDuckedEyeDistanceFromTop;
	private Vector3 _origCameraOffset;
	private float _origBodyHeight;
	private float _origDuckedHeight;
	private float _origPitchClamp;
	private bool _origUseInputControls;
	private SithMoveModeWalk _sithWalkMode;
	private SithMoveModeSwim _sithSwimMode;

	// Water state (JKDF2 thing origin in an underwater sector), splashes, bubbles and breath.
	private bool _waterStateInit;
	private bool _inWater;
	private Vector3 _lastWaterOrigin;
	private Vector3 _lastWaterVelocity;
	private TimeUntil _nextBubbles;
	private float _breathSeconds;
	private int _appliedSurfaceJumpSerial;
	private bool _initialized;
	private bool _detached;

	// Sound classes (character specific + ky.snd fallback).
	private SndClassFile _soundClass;
	private SndClassFile _fallbackSoundClass;
	private SoundHandle _fallingHandle;

	// Camera state.
	private float _landCamOffsetZ;
	private float _landCamVelZ;

	// Third-person puppet & locomotion state.
	private float _bodyYaw;
	private float _prevEyeYaw;
	private string _currentClip = "stand";
	private float _currentRate = 1f;
	private int _appliedClipSerial = -1;
	private bool _appliedLoop = true;
	private TimeUntil _actionUntil;
	private string _actionClip;
	private bool _actionHold;
	private bool _attackHandledThisFrame;
	private TimeUntil _nextFidget = 8f;
	private bool _wasSwimming;
	private bool _isJumpArc;
	private bool _jumpWasLeap;
	private string _jumpClip = "rising";
	private string _turnHoldSubmode;
	private float _turnHoldTimer;
	private bool _wasRunAnim;

	// Visual crouch grounding & camera-synced posture blend state.
	private float _baseVisualLocalZ = 46.84f;

	// Swim hull: 40 tall, centred on the thing origin; the eye stays the same 16 units above the origin as when standing.
	private const float SwimBodyHeight = 40f;
	private const float SwimEyeDistanceFromTop = 4f;
	private bool _swimPose;
	private float OriginHeight => _swimPose ? SwimBodyHeight * 0.5f : _baseVisualLocalZ;
	private float _visualLocalZ = 46.84f;
	private float _footSoleOffset = 1.8f;
	private bool _wasTargetCrouch;
	private float _prevCamDuck;
	private bool _postureBlendActive;
	private KeyFile _postureFromKey;
	private float _postureFromFrame;
	private float _postureFromRate;
	private float _postureFromDuration;
	private bool _postureFromLoop;
	private float _postureBlendElapsed;
	private float _postureBlendDuration = 0.10f;

	// Decoupled upper-body attack / action overlay (ky.3do type 0x01 / 0x02 / 0x04 / 0x08 nodes).
	private static readonly (int NodeIndex, string BoneName)[] UpperBodyNodeSpecs =
	[
		(1, "$$$dummy_1"),
		(17, "k_torso"),
		(7, "k_lshouldr"),
		(5, "k_lforearm"),
		(6, "k_lhand"),
		(13, "k_rshouldr"),
		(11, "k_rforearm"),
		(12, "k_rhand"),
		(16, "k_neck"),
		(15, "k_head"),
	];

	private static readonly (int NodeIndex, string BoneName, float Weight)[] AimPitchNodeSpecs =
	[
		(17, "k_torso", 0.5f),
		(16, "k_neck", 0.5f),
		(13, "k_rshouldr", 0.3f),
		(7, "k_lshouldr", 0.3f),
	];

	private Model3do _model3do;
	private GameObject _hipBoneGo;
	private GameObject _lfootBoneGo;
	private GameObject _rfootBoneGo;
	private readonly List<(int NodeIndex, GameObject BoneGo)> _upperBones = [];
	private readonly HashSet<int> _upperBoneIndices = [];
	private readonly List<(int NodeIndex, GameObject BoneGo, float Weight)> _aimPitchBones = [];
	private bool _aimPitchApplied;
	private string _aimLastClip;
	private float _aimBlendElapsed;
	private bool _aimBlendActive;
	private readonly Dictionary<int, Transform> _aimLastUnpitchedTx = [];
	private readonly Dictionary<int, Transform> _aimBlendFromTx = [];
	private readonly List<(int NodeIndex, GameObject BoneGo)> _allBones = [];
	private readonly Dictionary<string, float> _clipDurationCache = new( StringComparer.OrdinalIgnoreCase );
	private KeyFile _upperKey;
	private string _upperClipName;
	private float _upperTime;
	private float _upperDuration;
	private bool _upperHold;
	private int _appliedUpperSerial = -1;
	private bool _actionCanDecouple;
	private float _upperWeight;
	private bool _upperFadingOut;
	private string _cachedBaseKeyClip;
	private KeyFile _cachedBaseKey;

	// AFK idle showcase camera & fidget state (OpenJKDF2 sithControl_msIdle > 30s).
	private float _idleElapsed;
	private bool _idleCameraActive;
	private float _idleOrbitYaw;
	private float _idleCamDist = IdleCameraDistance;
	private Angles _idleLastEyeAngles;
	private bool _idleEyeAnglesInit;
	private bool _isFidgetAction;

	// Possessor death & JK-style orbit death camera state.
	private bool IsDead => Mannequin.IsValid() && Mannequin.IsPossessorDead;
	private bool _localDeathActive;
	private float _deathElapsed;
	private float _deathOrbitYaw;
	private float _deathCamDist = 115f;
	private bool _awaitingDeathAttackRelease;
	private bool _deathRespawnRequested;

	// Footstep distance tracking.
	private Vector3 _lastStepPos;
	private float _stepDistance;
	private bool _stepLeftNext;

	// Active weapon & saber state.
	private BaseCombatWeapon _lastActiveWeapon;
	private readonly HashSet<SithLightsaber> _coloredSabers = [];

	// Hold-use unpossess tracking.
	private bool _awaitingInitialUseRelease;
	private float _useHoldTime;

	int ICameraModifier.CameraOrder => 60;

	internal void Initialize( SithCharacterMannequin mannequin, PlayerController controller )
	{
		if ( _initialized || !mannequin.IsValid() || !controller.IsValid() )
			return;

		Mannequin = mannequin;
		Controller = controller;

		var model = mannequin.EnsureModelLoaded();
		if ( model is null || model.IsError )
		{
			Destroy();
			return;
		}

		// Snapshot original PlayerController & body settings.
		_origRenderer = controller.Renderer;
		_origBodyGo = controller.Renderer.IsValid() ? controller.Renderer.GameObject : null;
		_origUseAnimatorControls = controller.UseAnimatorControls;
		_origEnableFootstepSounds = controller.EnableFootstepSounds;
		_origHideBodyInFirstPerson = controller.HideBodyInFirstPerson;
		_origCastShadowsInFirstPerson = controller.CastShadowsInFirstPerson;
		_origWalkSpeed = controller.WalkSpeed;
		_origRunSpeed = controller.RunSpeed;
		_origDuckedSpeed = controller.DuckedSpeed;
		_origJumpSpeed = controller.JumpSpeed;
		_origEyeDistanceFromTop = controller.EyeDistanceFromTop;
		_origDuckedEyeDistanceFromTop = controller.DuckedEyeDistanceFromTop;
		_origCameraOffset = controller.CameraOffset;
		_origBodyHeight = controller.BodyHeight;
		_origDuckedHeight = controller.DuckedHeight;
		_origPitchClamp = controller.PitchClamp;
		_origUseInputControls = controller.UseInputControls;

		if ( _origBodyGo.IsValid() && _origBodyGo != controller.GameObject )
			_origBodyGo.Enabled = false;

		_bodyRoot = new GameObject( controller.GameObject, true, "SithCharacterBody" );
		_bodyRoot.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;

		_bodyVisual = new GameObject( _bodyRoot, true, "Model" )
		{
			LocalPosition = Vector3.Up * -model.Bounds.Mins.z
		};
		_bodyVisual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;

		_bodyRenderer = _bodyVisual.AddComponent<SkinnedModelRenderer>();
		_bodyRenderer.CreateBoneObjects = true;
		_bodyRenderer.Model = model;
		_bodyRenderer.UseAnimGraph = false;
		_bodyRenderer.Sequence.Blending = true;

		_baseVisualLocalZ = -model.Bounds.Mins.z;
		_visualLocalZ = _baseVisualLocalZ;
		_footSoleOffset = ComputeFootSoleOffset( model );
		CacheUpperBodyBoneRig( mannequin, model );

		controller.Renderer = _bodyRenderer;
		controller.UseAnimatorControls = false;
		controller.EnableFootstepSounds = false;
		controller.HideBodyInFirstPerson = true;
		controller.CastShadowsInFirstPerson = true;
		controller.PitchClamp = 75f;

		var clampedAngles = controller.EyeAngles;
		clampedAngles.pitch = clampedAngles.pitch.Clamp( -75f, 75f );
		controller.EyeAngles = clampedAngles;

		// Authentic JKDF2 walkplayer physics (JK1.GOB 01narshadda.jkl + sithControl.c: 0.667 / 1.333 / 0.333 / 1.5 JKU at 300 u/JKU).
		controller.WalkSpeed = 200f;
		controller.RunSpeed = 400f;
		controller.DuckedSpeed = 100f;
		controller.DuckedHeight = 50f;
		controller.JumpSpeed = 340f;
		controller.EyeDistanceFromTop = 9f;
		controller.DuckedEyeDistanceFromTop = 8f;
		_idleLastEyeAngles = controller.EyeAngles;
		_idleEyeAnglesInit = true;

		if ( !controller.IsProxy )
		{
			var baseWalk = controller.GameObject.Components.GetAll<Sandbox.Movement.MoveModeWalk>( FindMode.EverythingInSelf )
				.FirstOrDefault( m => m is not SithMoveModeWalk );
			_sithWalkMode = controller.GameObject.AddComponent<SithMoveModeWalk>();
			if ( baseWalk is not null )
			{
				_sithWalkMode.GroundAngle = baseWalk.GroundAngle;
				_sithWalkMode.StepUpHeight = baseWalk.StepUpHeight;
				_sithWalkMode.StepDownHeight = baseWalk.StepDownHeight;
				_sithWalkMode.EnableBunnyHopping = baseWalk.EnableBunnyHopping;
				_sithWalkMode.BunnyHopRecoveryTime = baseWalk.BunnyHopRecoveryTime;
				_sithWalkMode.JumpMomentumRetention = baseWalk.JumpMomentumRetention;
			}

			_sithSwimMode = controller.GameObject.AddComponent<SithMoveModeSwim>();
			_sithSwimMode.OriginHeight = _baseVisualLocalZ;
		}

		var mount = mannequin.ContentMount;
		if ( mount is not null )
		{
			_fallbackSoundClass = mount.FindSoundClass( "ky.snd" );
			_soundClass = !string.IsNullOrWhiteSpace( mannequin.SoundClass )
				? mount.FindSoundClass( mannequin.SoundClass ) ?? _fallbackSoundClass
				: _fallbackSoundClass;
		}

		_bodyYaw = controller.EyeAngles.yaw;
		_prevEyeYaw = _bodyYaw;
		_bodyRoot.WorldRotation = Rotation.FromYaw( _bodyYaw );
		_lastStepPos = controller.WorldPosition;
		_nextFidget = Game.Random.Float( 6f, 12f );

		if ( !controller.IsProxy && !string.IsNullOrWhiteSpace( controller.UseButton ) )
			_awaitingInitialUseRelease = Input.Down( controller.UseButton );

		_initialized = true;

		if ( !controller.IsProxy )
			mannequin.SyncedVisualLocalZ = _baseVisualLocalZ;

		CacheLocomotionClipDurations();
		PlayClipOnRenderer( "stand", loop: true, rate: 1f, restart: true );
		RefreshCurrentWeaponAttachment( force: true );
	}

	private void CacheLocomotionClipDurations()
	{
		_clipDurationCache.Clear();
		if ( !_bodyRenderer.IsValid() || _bodyRenderer.Model is null )
			return;

		_bodyRenderer.UseAnimGraph = false;
		foreach ( var clip in new[] { "turnleft", "turnright", "strafeleft", "straferight", "m2_strafeleft", "m2_straferight" } )
		{
			var resolved = FindAnimationName( clip );
			if ( resolved is null || _clipDurationCache.ContainsKey( resolved ) )
				continue;

			_bodyRenderer.Sequence.Name = resolved;
			_clipDurationCache[resolved] = _bodyRenderer.Sequence.Duration;
		}
	}

	private float GetCachedClipDuration( string clipName )
	{
		if ( string.IsNullOrWhiteSpace( clipName ) )
			return 0f;

		if ( _clipDurationCache.TryGetValue( clipName, out float cached ) )
			return cached;

		var resolved = FindAnimationName( clipName );
		if ( resolved is null )
			return 0f;

		if ( _clipDurationCache.TryGetValue( resolved, out cached ) )
			return cached;

		return 0f;
	}

	private float ComputeFootSoleOffset( Model model )
	{
		var lf = model.Bones.GetBone( "k_lfoot" );
		var rf = model.Bones.GetBone( "k_rfoot" );
		float minFootZ = float.MaxValue;
		if ( lf is not null ) minFootZ = MathF.Min( minFootZ, lf.LocalTransform.Position.z );
		if ( rf is not null ) minFootZ = MathF.Min( minFootZ, rf.LocalTransform.Position.z );
		if ( minFootZ == float.MaxValue )
			return 1.8f;

		return Math.Clamp( minFootZ - model.Bounds.Mins.z, 0.5f, 4.0f );
	}

	private void CacheUpperBodyBoneRig( SithCharacterMannequin mannequin, Model model )
	{
		_upperBones.Clear();
		_upperBoneIndices.Clear();
		_allBones.Clear();
		_aimPitchBones.Clear();
		_aimPitchApplied = false;
		_aimLastClip = null;
		_aimBlendActive = false;
		_aimLastUnpitchedTx.Clear();
		_aimBlendFromTx.Clear();
		_hipBoneGo = null;
		_lfootBoneGo = null;
		_rfootBoneGo = null;
		_model3do = mannequin.ContentMount?.TryLoadModel3do( mannequin.Model3do )
			?? mannequin.ContentMount?.TryLoadModel3do( "ky.3do" );

		if ( !_bodyRenderer.IsValid() || _model3do is null )
			return;

		_hipBoneGo = _bodyRenderer.GetBoneObject( "k_hip" );
		_lfootBoneGo = _bodyRenderer.GetBoneObject( "k_lfoot" );
		_rfootBoneGo = _bodyRenderer.GetBoneObject( "k_rfoot" );
		var torsoGo = _bodyRenderer.GetBoneObject( "k_torso" );

		foreach ( var (nodeIdx, boneName) in UpperBodyNodeSpecs )
		{
			var boneGo = _bodyRenderer.GetBoneObject( boneName );
			if ( !boneGo.IsValid() && nodeIdx == 1 && torsoGo.IsValid() )
				boneGo = torsoGo.Parent;

			if ( boneGo.IsValid() )
			{
				_upperBones.Add( (nodeIdx, boneGo) );
				_upperBoneIndices.Add( nodeIdx );
			}
		}

		var usedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < _model3do.HierarchyNodes.Length; i++ )
		{
			var raw = string.IsNullOrWhiteSpace( _model3do.HierarchyNodes[i]?.Name ) ? $"node_{i}" : _model3do.HierarchyNodes[i].Name;
			var unique = raw;
			int suffix = 1;
			while ( !usedNames.Add( unique ) )
				unique = $"{raw}_{suffix++}";

			var boneGo = _bodyRenderer.GetBoneObject( unique );
			if ( !boneGo.IsValid() && i == 1 && torsoGo.IsValid() )
				boneGo = torsoGo.Parent;

			if ( boneGo.IsValid() )
				_allBones.Add( (i, boneGo) );
		}

		foreach ( var (nodeIdx, boneName, weight) in AimPitchNodeSpecs )
		{
			var boneGo = _bodyRenderer.GetBoneObject( boneName );
			if ( boneGo.IsValid() )
				_aimPitchBones.Add( (nodeIdx, boneGo, weight) );
		}
	}

	internal void DetachAndDestroy()
	{
		if ( _detached )
			return;
		_detached = true;

		SithMount.StopSoundHandle( ref _fallingHandle, 0.05f );
		_landCamOffsetZ = 0f;
		_landCamVelZ = 0f;
		ClearPostureBlend();
		ClearUpperBodyOverlay( syncToMannequin: false, immediate: true );
		ClearAimPitchOverlay();

		if ( _initialized && Controller.IsValid() && !Controller.GameObject.IsDestroyed )
		{
			if ( _swimPose && !Controller.IsProxy )
				Controller.WorldPosition -= Vector3.Up * (_baseVisualLocalZ - SwimBodyHeight * 0.5f);
			_swimPose = false;

			Controller.Renderer = _origRenderer;
			Controller.UseAnimatorControls = _origUseAnimatorControls;
			Controller.EnableFootstepSounds = _origEnableFootstepSounds;
			Controller.HideBodyInFirstPerson = _origHideBodyInFirstPerson;
			Controller.CastShadowsInFirstPerson = _origCastShadowsInFirstPerson;
			Controller.WalkSpeed = _origWalkSpeed;
			Controller.RunSpeed = _origRunSpeed;
			Controller.DuckedSpeed = _origDuckedSpeed;
			Controller.JumpSpeed = _origJumpSpeed;
			Controller.EyeDistanceFromTop = _origEyeDistanceFromTop;
			Controller.DuckedEyeDistanceFromTop = _origDuckedEyeDistanceFromTop;
			Controller.CameraOffset = _origCameraOffset;
			Controller.BodyHeight = _origBodyHeight;
			Controller.DuckedHeight = _origDuckedHeight;
			Controller.PitchClamp = _origPitchClamp;
			Controller.UseInputControls = _origUseInputControls;

			if ( _sithWalkMode.IsValid() )
			{
				_sithWalkMode.PendingDetach = true;
				if ( !ReferenceEquals( Controller.Mode, _sithWalkMode ) )
					_sithWalkMode.Destroy();
				_sithWalkMode = null;
			}

			if ( _sithSwimMode.IsValid() )
			{
				_sithSwimMode.PendingDetach = true;
				if ( !ReferenceEquals( Controller.Mode, _sithSwimMode ) )
					_sithSwimMode.Destroy();
				else
					Controller.IsSwimming = false;
				_sithSwimMode = null;
			}

			if ( _origBodyGo.IsValid() && !_origBodyGo.IsDestroyed )
				_origBodyGo.Enabled = true;

			if ( GetActiveWeapon() is { IsValid: true } activeWeapon )
			{
				if ( activeWeapon is SithWeapon sithWeapon )
					sithWeapon.RefreshWorldModel();
				else
					RestoreNonSithWeaponWorldModel( activeWeapon );
			}
		}

		if ( _bodyRoot.IsValid() )
			_bodyRoot.Destroy();
		_bodyRoot = null;
		_bodyVisual = null;
		_bodyRenderer = null;

		if ( IsValid )
			Destroy();
	}

	protected override void OnDestroy()
	{
		DetachAndDestroy();
		base.OnDestroy();
	}

	protected override void OnUpdate()
	{
		if ( !_initialized || _detached )
			return;

		if ( !Mannequin.IsValid() || Mannequin.GameObject.IsDestroyed || !Controller.IsValid() || Controller.GameObject.IsDestroyed )
		{
			DetachAndDestroy();
			return;
		}

		if ( Controller.IsProxy )
		{
			ApplyProxyState();
			RefreshCurrentWeaponAttachment( force: false );
			UpdateWaterState( isProxy: true );
			return;
		}

		// Keep mannequin co-located with the possessing player for network PVS & ownership consistency.
		Mannequin.WorldPosition = Controller.WorldPosition - Vector3.Up * Mannequin.FeetOffsetZ;
		MuteSandboxDamageSounds();

		if ( IsDead )
		{
			UpdateOwnerDeathState();
			_attackHandledThisFrame = false;
			return;
		}

		if ( CheckHoldToUnpossess() )
			return;

		RefreshCurrentWeaponAttachment( force: false );
		UpdateWaterState( isProxy: false );
		UpdateOwnerIdleState();
		UpdateLandingCameraSpring();
		UpdateOwnerBodyYaw();
		UpdateOwnerPuppetAnimation();
		UpdatePostureBlend();
		UpdateUpperBodyOverlay( isProxy: false );
		UpdateAimPitchOverlay( isProxy: false );
		UpdateOwnerVisualGrounding();
		UpdateOwnerFootsteps();
		UpdateFallingAudio();

		_attackHandledThisFrame = false;
	}

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !_initialized || _detached || !Controller.IsValid() || Controller.IsProxy || Scene.Camera != camera )
			return;

		float wideFov = Screen.CreateVerticalFieldOfView( 100f, 9f / 16f );

		if ( IsDead )
		{
			var focus = Controller.WorldPosition + Vector3.Up * 20f;
			var orbitRot = new Angles( 32f, _deathOrbitYaw, 0f ).ToRotation();
			var desiredOffset = orbitRot.Backward * 115f;
			float maxDist = desiredOffset.Length;

			var tr = Scene.Trace.FromTo( focus, focus + desiredOffset )
				.IgnoreGameObjectHierarchy( Controller.GameObject.Root )
				.Radius( 8f )
				.WithoutTags( Controller.CameraCollisionIgnore )
				.Run();

			if ( tr.StartedSolid )
				_deathCamDist = _deathCamDist.LerpTo( maxDist, Time.Delta * 100f );
			else if ( tr.Distance < _deathCamDist )
				_deathCamDist = _deathCamDist.LerpTo( tr.Distance, Time.Delta * 200f );
			else
				_deathCamDist = _deathCamDist.LerpTo( tr.Distance, Time.Delta * 6f );

			var camPos = focus + desiredOffset.Normal * _deathCamDist;
			var toFocus = focus - camPos;

			view.Position = camPos;
			view.Rotation = toFocus.LengthSquared > 1e-4f
				? Rotation.LookAt( toFocus.Normal, Vector3.Up )
				: orbitRot;
			view.FieldOfView = MathF.Max( view.FieldOfView, wideFov );

			camera.RenderExcludeTags.Add( "firstperson" );
			camera.RenderExcludeTags.Remove( "viewer" );
			return;
		}

		// Do not fight prop-driving or disabled camera controls.
		if ( !Controller.UseCameraControls || !Controller.UseInputControls )
			return;

		if ( !_idleCameraActive )
		{
			_bodyYaw = Controller.EyeAngles.yaw;
			if ( _bodyRoot.IsValid() )
				_bodyRoot.WorldRotation = Rotation.FromYaw( _bodyYaw );
		}

		view.FieldOfView = MathF.Max( view.FieldOfView, wideFov );

		// sithRender.c: the FOV breathes by one degree while the camera sector is underwater.
		if ( SithUnderwaterView.CameraUnderwater )
			view.FieldOfView += SithUnderwaterView.FovWobbleDegrees;

		if ( _idleCameraActive )
		{
			var idleFocus = Controller.WorldPosition + Vector3.Up * 36f;
			var idleRot = new Angles( 12f, _idleOrbitYaw, 0f ).ToRotation();
			var idleDesired = idleRot.Backward * IdleCameraDistance;
			float idleMaxDist = idleDesired.Length;

			var idleTr = Scene.Trace.FromTo( idleFocus, idleFocus + idleDesired )
				.IgnoreGameObjectHierarchy( Controller.GameObject.Root )
				.Radius( 8f )
				.WithoutTags( Controller.CameraCollisionIgnore )
				.Run();

			if ( idleTr.StartedSolid )
				_idleCamDist = _idleCamDist.LerpTo( idleMaxDist, Time.Delta * 100f );
			else if ( idleTr.Distance < _idleCamDist )
				_idleCamDist = _idleCamDist.LerpTo( idleTr.Distance, Time.Delta * 200f );
			else
				_idleCamDist = _idleCamDist.LerpTo( idleTr.Distance, Time.Delta * 6f );

			var idleCamPos = idleFocus + idleDesired.Normal * _idleCamDist;
			var idleToFocus = idleFocus - idleCamPos;

			view.Position = idleCamPos;
			view.Rotation = idleToFocus.LengthSquared > 1e-4f
				? Rotation.LookAt( idleToFocus.Normal, Vector3.Up )
				: idleRot;

			camera.RenderExcludeTags.Add( "firstperson" );
			camera.RenderExcludeTags.Remove( "viewer" );
			return;
		}

		if ( !Controller.ThirdPerson )
		{
			// JKDF2 first-person strafe roll (sithCamera.c:285: clamp(5.0 * dot(rvec, vel), -8, 8) deg, no smoothing).
			float lateralSpeed = view.Rotation.Right.Dot( Controller.Velocity );
			float roll = Math.Clamp( 5.0f * (lateralSpeed / 300f), -8.0f, 8.0f );
			if ( MathF.Abs( roll ) > 0.01f )
				view.Rotation *= Rotation.FromRoll( roll );
			return;
		}

		// JKDF2 third-person over-shoulder camera (sithCamera.c type 4: locked rig + quick slight landing dip).
		var eyePos = Controller.EyeTransform.Position + Vector3.Up * _landCamOffsetZ;
		var eyeRot = Controller.EyeAngles.ToRotation();
		var desiredOffsetTp = eyeRot.Backward * 115f + eyeRot.Up * 28f;
		float maxDistTp = desiredOffsetTp.Length;

		var trTp = Scene.Trace.FromTo( eyePos, eyePos + desiredOffsetTp )
			.IgnoreGameObjectHierarchy( Controller.GameObject.Root )
			.Radius( 8f )
			.WithoutTags( Controller.CameraCollisionIgnore )
			.Run();

		float lockedDist = trTp.Hit && !trTp.StartedSolid ? trTp.Distance : maxDistTp;
		var camPosTp = eyePos + desiredOffsetTp.Normal * lockedDist;
		var lookTarget = eyePos + eyeRot.Forward * 160f;
		var toLook = lookTarget - camPosTp;

		view.Position = camPosTp;
		view.Rotation = toLook.LengthSquared > 1e-4f
			? Rotation.LookAt( toLook.Normal, Vector3.Up )
			: eyeRot;

		camera.RenderExcludeTags.Add( "firstperson" );
		camera.RenderExcludeTags.Remove( "viewer" );
	}

	void PlayerController.IEvents.StartPressing( Component target )
	{
		if ( !_initialized || _detached || Controller.IsProxy || IsDead )
			return;

		if ( target is SithCharacterMannequin )
			return;

		TriggerActionClip( "activate", 0.35f, allowModePrefix: true, upperBody: true );
	}

	void PlayerController.IEvents.OnJumped()
	{
		if ( !_initialized || _detached || Controller.IsProxy || IsDead )
			return;

		if ( Controller.IsSwimming )
		{
			_isJumpArc = false;
			_jumpWasLeap = false;
			CancelFidgetIfActive();
			PlaySoundEvent( "jumpwater" );
			return;
		}

		// Jumping cancels any full-body action/fidget so rising/leap plays reliably.
		ClearPostureBlend();
		CancelFidgetIfActive();
		if ( _actionHold && _actionCanDecouple && !string.IsNullOrWhiteSpace( _actionClip ) && GetActiveWeapon() is SithThermalDetonator )
		{
			StartUpperBodyOverlay( _actionClip, 0.2f, holdLastFrame: true, syncToMannequin: true, initialTime: _bodyRenderer.IsValid() ? _bodyRenderer.Sequence.Time : 0f, initialWeight: 1f );
		}
		_actionUntil = 0f;
		_actionClip = null;
		_actionHold = false;
		_actionCanDecouple = false;

		var horiz = Controller.Velocity.WithZ( 0f );
		float forwardSpeed = horiz.Dot( Rotation.FromYaw( _bodyYaw ).Forward );
		bool movingForward = forwardSpeed > 8f || Input.AnalogMove.x > 0.1f;

		_isJumpArc = true;
		_jumpWasLeap = movingForward;
		_jumpClip = movingForward ? "leap" : "rising";

		var activeWeapon = GetActiveWeapon();
		int baseMode = GetBaseArmedMode( activeWeapon );
		SyncClipToMannequin( ResolveModeClip( baseMode, baseMode, _jumpClip ), loop: false, rate: 1f, restart: true );

		var tag = GetGroundSurfaceCategory();
		string ev = tag switch
		{
			"metal" => "jumpmetal",
			"earth" => "jumpearth",
			_ => "jump"
		};

		if ( !PlaySoundEvent( ev ) )
			PlaySoundEvent( "jump" );
	}

	void PlayerController.IEvents.OnLanded( float distance, Vector3 impactVelocity )
	{
		if ( !_initialized || _detached || Controller.IsProxy || IsDead )
			return;

		_isJumpArc = false;
		_jumpWasLeap = false;
		SithMount.StopSoundHandle( ref _fallingHandle, 0.04f );

		float impactSpeed = -impactVelocity.z;
		float horizSpeed = Controller.Velocity.WithZ( 0f ).Length;
		if ( !Controller.IsSwimming && impactSpeed > 140f )
		{
			float strength = Math.Clamp( (impactSpeed - 120f) / 340f, 0.3f, 1.2f );
			_landCamVelZ = MathF.Min( _landCamVelZ, -strength * 220f );
		}

		if ( Controller.IsDucking )
		{
			// Crouched landing skips drop/land and immediately starts crouchforward.
			if ( !_actionUntil )
				_actionUntil = 0f;

			ClearPostureBlend();
			CancelFidgetIfActive();
			_wasTargetCrouch = true;
			_prevCamDuck = 1f;

			int baseMode = GetBaseArmedMode( GetActiveWeapon() );
			var crouchClip = ResolveModeClip( baseMode, baseMode, "crouchforward" );
			SyncClipToMannequin( crouchClip, loop: true, rate: horizSpeed < 8f ? 0f : Math.Clamp( horizSpeed / 110f, 0.35f, 1.6f ), restart: true );
		}
		else if ( impactSpeed > 40f || distance > 4f )
		{
			TriggerActionClip( "land", 0.16f, allowModePrefix: true, maxDuration: horizSpeed > 120f ? 0.16f : 0.24f );
		}

		if ( Controller.IsSwimming )
		{
			PlaySoundEvent( "landwater" );
			return;
		}

		if ( impactSpeed > 520f && PlaySoundEvent( "landhurt" ) )
			return;

		var tag = GetGroundSurfaceCategory();
		string ev = tag switch
		{
			"metal" => "landmetal",
			"earth" => "landearth",
			_ => "landhard"
		};

		if ( !PlaySoundEvent( ev ) )
			PlaySoundEvent( "landhard" );
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !_initialized || _detached || !weapon.IsValid() || !ReferenceEquals( weapon.Holder, Controller ) )
			return;

		if ( !weapon.GameObject.Active )
			return;

		if ( string.Equals( name, WeaponEvents.Deploy, StringComparison.OrdinalIgnoreCase ) )
		{
			RefreshCurrentWeaponAttachment( force: true );

			if ( !Controller.IsProxy )
			{
				int baseMode = GetBaseArmedMode( weapon );
				string drawClip = baseMode switch
				{
					2 => "drawsaber",
					1 => "drawgun",
					_ => "drawfists"
				};
				TriggerActionClip( drawClip, 0.35f, allowModePrefix: true, upperBody: true );
			}
		}
		else if ( string.Equals( name, WeaponEvents.Attack, StringComparison.OrdinalIgnoreCase ) )
		{
			if ( !Controller.IsProxy && !_attackHandledThisFrame )
			{
				int baseMode = GetBaseArmedMode( weapon );
				if ( baseMode == 2 )
					TriggerActionClip( "saber_quick1", 0.35f, allowModePrefix: false, upperBody: true );
				else if ( baseMode == 1 )
					TriggerActionClip( "fire", 0.25f, allowModePrefix: true, upperBody: true );
				else
					TriggerActionClip( "fire", 0.35f, allowModePrefix: true, upperBody: true );
			}
		}
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !_initialized || _detached || !Controller.IsValid() || e.Victim != Controller.GameObject )
			return;

		if ( IsDead )
			e.Cancelled = true;
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !_initialized || _detached || !Controller.IsValid() || e.Victim != Controller.GameObject || IsDead )
			return;

		bool isEnergy = e.DamageInfo.Tags.Contains( "bullet" ) || e.DamageInfo.Tags.Contains( "laser" );
		bool isFire = e.DamageInfo.Tags.Contains( "fire" ) || e.DamageInfo.Tags.Contains( "explosion" );
		bool isDrown = e.DamageInfo.Tags.Contains( "drown" );

		// The killing drowning tick plays the drowned sound from the death feedback instead.
		if ( isDrown && Controller.Components.Get<Component.IDamageable>() is { Health: < 1f } )
			return;

		Mannequin?.BroadcastHurtFeedback( isEnergy, isFire, isDrown );
	}

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e )
	{
		if ( !_initialized || _detached || !Controller.IsValid() || e.Victim != Controller.GameObject )
			return;

		// Keep possession alive so we avoid Citizen ragdoll NRE and show the JK-style death camera.
		e.Cancelled = true;
		e.CreateRagdoll = false;

		if ( Networking.IsHost && Mannequin.IsValid() && !Mannequin.IsPossessorDead )
		{
			bool isBlast = e.DamageInfo.Tags.Contains( "explosion" ) || e.DamageInfo.Tags.Contains( "blast" );
			Mannequin.EnterPossessorDeathOnHost( isBlast, e.DamageInfo.Tags.Contains( "drown" ) );
		}
	}

	internal void OnHurtFeedback( bool isEnergy, bool isFire, bool isDrown = false )
	{
		if ( !_initialized || _detached || IsDead )
			return;

		// Drowning has its own sound and nothing else; other damage keeps the normal hurt sounds, underwater too.
		if ( isDrown )
		{
			if ( Controller.IsValid() && !Controller.IsProxy )
				PlaySoundEvent( "drowning" );
			return;
		}

		if ( !Controller.IsProxy )
			TriggerActionClip( "hit", 0.28f, allowModePrefix: true, upperBody: true );

		string ev = isEnergy ? "hurtenergy" : isFire ? "hurtfire" : "hurtimpact";
		if ( !PlaySoundEvent( ev ) )
			PlaySoundEvent( "hurtimpact" );
	}

	internal void OnDeathFeedback( bool isBlast, bool isDrown = false )
	{
		if ( !_initialized || _detached )
			return;

		SithMount.StopSoundHandle( ref _fallingHandle, 0.04f );
		string deathSound = isDrown ? "drowned" : Game.Random.Int( 0, 1 ) == 0 ? "death1" : "death2";
		if ( !PlaySoundEvent( deathSound ) )
			PlaySoundEvent( "death1" );

		if ( Controller.IsValid() && !Controller.IsProxy )
			SyncClipToMannequin( ResolveDeathClip( isBlast ), loop: false, rate: 1f, restart: true );
	}

	/// <summary>In water only the swim-mode deaths (m3_death, m3_death2) are used, whatever dealt the damage.</summary>
	private string ResolveDeathClip( bool isBlast )
	{
		if ( _inWater )
		{
			var swimDeath = FindAnimationName( isBlast ? "m3_death2" : "m3_death" )
				?? FindAnimationName( "m3_death" )
				?? FindAnimationName( "m3_death2" );
			if ( swimDeath is not null )
				return swimDeath;
		}

		int baseMode = GetBaseArmedMode( GetActiveWeapon() );
		var clip = ResolveModeClip( baseMode, baseMode, isBlast ? "death2" : "death" );
		if ( string.IsNullOrWhiteSpace( clip ) || !clip.Contains( "death", StringComparison.OrdinalIgnoreCase ) )
			clip = ResolveModeClip( 0, 0, isBlast ? "death2" : "death" );

		return clip;
	}

	internal void PlaySaberSlash( string povClip )
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		_attackHandledThisFrame = true;

		if ( Controller.IsSwimming )
		{
			TriggerActionClip( "fire", 0.35f, allowModePrefix: true );
			return;
		}

		string clip = povClip switch
		{
			"slash_stand2" => "saber_stand2",
			"slash_stand1" => "saber_stand1",
			"slash_quick2" => "saber_quick2",
			"slash_right" => "saber_right",
			"slash_left" => "saber_left",
			"slash_back1" => "saber_back1",
			"slash_back2" => "saber_back2",
			"slash_heavy" => "saber_heavy",
			_ => "saber_quick1"
		};

		TriggerActionClip( clip, povClip == "slash_heavy" ? 0.55f : 0.35f, allowModePrefix: false, upperBody: true );
	}

	internal void PlaySaberBlock( int blockIndex )
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		string clip = (Math.Abs( blockIndex ) % 3) switch
		{
			0 => "saber_block0",
			1 => "saber_block1",
			_ => "saber_block2"
		};

		TriggerActionClip( clip, 0.32f, allowModePrefix: false, upperBody: true );
	}

	internal void PlayFistPunch( bool isRight )
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		_attackHandledThisFrame = true;
		TriggerActionClip( isRight ? "fire2" : "fire", 0.38f, allowModePrefix: true, upperBody: true );
	}

	internal void PlayGunFire( bool heavy )
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		_attackHandledThisFrame = true;
		TriggerActionClip( heavy ? "fire2" : "fire", heavy ? 0.35f : 0.20f, allowModePrefix: true, upperBody: true );
	}

	internal void PlayThrowWindup()
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		_attackHandledThisFrame = true;
		TriggerActionClip( "windup", 0.35f, allowModePrefix: true, holdLastFrame: true, upperBody: true );
	}

	internal void PlayThrowToss()
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		_attackHandledThisFrame = true;
		_actionHold = false;
		TriggerActionClip( "toss", 0.40f, allowModePrefix: true, upperBody: true );
	}

	internal void PlayChargePlace()
	{
		if ( !_initialized || _detached || Controller.IsProxy )
			return;

		_attackHandledThisFrame = true;
		TriggerActionClip( "place", 0.40f, allowModePrefix: true );
	}

	private bool CheckHoldToUnpossess()
	{
		var useBtn = Controller.UseButton;
		if ( string.IsNullOrWhiteSpace( useBtn ) )
			return false;

		if ( _awaitingInitialUseRelease )
		{
			if ( !Input.Down( useBtn ) )
				_awaitingInitialUseRelease = false;
			_useHoldTime = 0f;
			return false;
		}

		if ( Input.Down( useBtn ) && !Controller.Hovered.IsValid() && !Controller.Pressed.IsValid() )
		{
			_useHoldTime += Time.Delta;
			if ( _useHoldTime >= UnpossessHoldSeconds )
			{
				_useHoldTime = 0f;
				TriggerUnpossess();
				return true;
			}
		}
		else
		{
			_useHoldTime = 0f;
		}

		return false;
	}

	internal void TriggerUnpossess()
	{
		if ( !Mannequin.IsValid() || !Controller.IsValid() || Controller.IsProxy )
			return;

		if ( Mannequin.ContentMount?.FindSoundUrl( "activate01.wav" ) is { } url )
			SithMount.PlaySoundAtPosition( url, Controller.EyePosition, 0.75f );

		Mannequin.RequestUnpossess( Controller.WorldPosition, _bodyYaw );
	}

	private void UpdateOwnerDeathState()
	{
		if ( !_localDeathActive )
		{
			_localDeathActive = true;
			_deathElapsed = 0f;
			_deathOrbitYaw = _bodyYaw + 180f;
			_deathCamDist = 115f;
			_deathRespawnRequested = false;
			_awaitingDeathAttackRelease = Input.Down( "attack1" );
			_actionUntil = 0f;
			_actionHold = false;
			_actionCanDecouple = false;
			_isFidgetAction = false;
			_idleElapsed = 0f;
			_idleCameraActive = false;
			_isJumpArc = false;
			_jumpWasLeap = false;
			_landCamOffsetZ = 0f;
			_landCamVelZ = 0f;
			ClearPostureBlend();
			ClearUpperBodyOverlay( syncToMannequin: true, immediate: true );
			ClearAimPitchOverlay();
			UpdateOwnerVisualGrounding();

			SithMount.StopSoundHandle( ref _fallingHandle, 0.04f );
			Controller.UseInputControls = false;
			Controller.WishVelocity = Vector3.Zero;

			if ( !_currentClip.Contains( "death", StringComparison.OrdinalIgnoreCase ) )
				SyncClipToMannequin( ResolveDeathClip( isBlast: false ), loop: false, rate: 1f, restart: true );
		}

		Controller.UseInputControls = false;
		Controller.WishVelocity = Vector3.Zero;
		RefreshCurrentWeaponAttachment( force: false );

		if ( Controller.Body.IsValid() )
		{
			var v = Controller.Body.Velocity;
			Controller.Body.Velocity = new Vector3( v.x * MathF.Max( 0f, 1f - Time.Delta * 8f ), v.y * MathF.Max( 0f, 1f - Time.Delta * 8f ), v.z );
		}

		_deathElapsed += Time.Delta;
		_deathOrbitYaw = NormalizeAngle( _deathOrbitYaw + Time.Delta * 22f );

		if ( _awaitingDeathAttackRelease && !Input.Down( "attack1" ) )
			_awaitingDeathAttackRelease = false;

		if ( _deathElapsed >= 0.5f && !_awaitingDeathAttackRelease && !_deathRespawnRequested && Input.Pressed( "attack1" ) )
		{
			_deathRespawnRequested = true;
			Mannequin?.RequestRespawnFromDeath();
		}
	}

	private void UpdateOwnerBodyYaw()
	{
		_bodyYaw = Controller.EyeAngles.yaw;
		if ( _bodyRoot.IsValid() )
			_bodyRoot.WorldRotation = Rotation.FromYaw( _bodyYaw );
	}

	private void UpdateOwnerPuppetAnimation()
	{
		bool swimming = Controller.IsSwimming;
		_wasSwimming = swimming;

		var activeWeapon = GetActiveWeapon();
		int baseMode = GetBaseArmedMode( activeWeapon );
		int mode = swimming ? baseMode + 3 : baseMode;

		if ( !_actionUntil )
		{
			// If crouching/moving begins mid-swing or windup, promote the decouplable clip to upper body so legs animate immediately.
			bool wantsLocomotion = Controller.IsDucking || Controller.Velocity.WithZ( 0f ).Length > 12f || Input.AnalogMove.LengthSquared > 0.01f;
			if ( _actionCanDecouple && wantsLocomotion && !string.IsNullOrWhiteSpace( _actionClip ) )
			{
				StartUpperBodyOverlay( _actionClip, 0.2f, _actionHold, syncToMannequin: true, initialTime: _bodyRenderer.IsValid() ? _bodyRenderer.Sequence.Time : 0f, initialWeight: 1f );
				_actionUntil = 0f;
				_actionHold = false;
				_actionCanDecouple = false;
			}
			else
			{
				return;
			}
		}

		if ( _actionHold && (Input.Down( "attack1" ) || Input.Down( "attack2" )) )
		{
			bool wantsLocomotion = Controller.IsDucking || Controller.Velocity.WithZ( 0f ).Length > 12f || Input.AnalogMove.LengthSquared > 0.01f;
			if ( _actionCanDecouple && wantsLocomotion && !string.IsNullOrWhiteSpace( _actionClip ) )
			{
				StartUpperBodyOverlay( _actionClip, 0.2f, holdLastFrame: true, syncToMannequin: true, initialTime: _bodyRenderer.IsValid() ? _bodyRenderer.Sequence.Time : 0f, initialWeight: 1f );
				_actionHold = false;
				_actionCanDecouple = false;
			}
			else
			{
				SyncClipToMannequin( _actionClip, loop: false, rate: 1f, restart: false );
				return;
			}
		}

		_actionHold = false;
		_actionCanDecouple = false;
		_isFidgetAction = false;

		var vel = Controller.Velocity;
		var horiz = vel.WithZ( 0f );
		float horizSpeed = horiz.Length;
		var facing = Rotation.FromYaw( _bodyYaw );
		float forwardSpeed = horiz.Dot( facing.Forward );
		float rightSpeed = horiz.Dot( facing.Right );
		bool holdingForward = Input.AnalogMove.x > 0.1f;
		bool holdingBackward = Input.AnalogMove.x < -0.1f;
		bool holdingPureStrafe = !holdingForward && !holdingBackward && MathF.Abs( Input.AnalogMove.y ) > 0.1f;
		bool movingForward = forwardSpeed > 8f || holdingForward;

		string submode;
		bool loop = true;
		float rate = 1f;
		bool forceRestart = false;

		float camDuck = GetCameraDuckFraction();
		bool grounded = !swimming && !Controller.IsAirborne;
		bool targetCrouch;
		if ( !grounded )
		{
			targetCrouch = false;
			if ( _postureBlendActive )
				ClearPostureBlend();
		}
		else if ( camDuck > 0.02f && camDuck < 0.98f )
		{
			if ( camDuck > _prevCamDuck + 0.0005f )
				targetCrouch = true;
			else if ( camDuck < _prevCamDuck - 0.0005f )
				targetCrouch = false;
			else
				targetCrouch = _wasTargetCrouch;
		}
		else
		{
			targetCrouch = Controller.IsDucking || camDuck >= 0.98f;
		}

		_prevCamDuck = camDuck;
		bool crouchTransitionStarted = grounded && targetCrouch != _wasTargetCrouch;
		_wasTargetCrouch = targetCrouch;

		float turnRate = 0f;
		if ( swimming )
		{
			_wasRunAnim = false;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;

			// sithPuppet_UpdateThingMove in water: the larger local velocity axis picks the submode, 0.02 JKU/s is
			// "still", and run starts at 0.5 JKU/s. Vertical-only motion treads water. Swim keys play at their own rate.
			float fwdJku = forwardSpeed / 300f;
			float rightJku = rightSpeed / 300f;
			if ( MathF.Abs( fwdJku ) > MathF.Abs( rightJku ) )
			{
				if ( MathF.Abs( fwdJku ) <= 0.02f )
					submode = "stand";
				else if ( fwdJku < 0f )
					submode = "walkback";
				else
					submode = fwdJku < 0.5f ? "walk" : "run";
			}
			else if ( MathF.Abs( rightJku ) <= 0.02f )
			{
				submode = "stand";
			}
			else
			{
				submode = rightJku < 0f ? "strafeleft" : "straferight";
			}
		}
		else if ( Controller.IsAirborne )
		{
			_wasRunAnim = false;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;
			if ( vel.z < -480f )
			{
				loop = false;
				submode = "fall";
			}
			else if ( vel.z > 0f )
			{
				loop = false;
				submode = movingForward ? "leap" : "rising";
			}
			else if ( _isJumpArc && _jumpWasLeap && movingForward && _bodyRenderer.Sequence.Time < _bodyRenderer.Sequence.Duration - 0.05f && vel.z > -320f )
			{
				loop = false;
				submode = "leap";
			}
			else
			{
				loop = false;
				submode = "drop";
			}
		}
		else if ( targetCrouch )
		{
			_wasRunAnim = false;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;
			submode = forwardSpeed < -10f ? "crouchback" : "crouchforward";
			rate = horizSpeed < 8f ? 0f : Math.Clamp( horizSpeed / 100f, 0.35f, 1.6f );
		}
		else if ( horizSpeed < 12f )
		{
			_wasRunAnim = false;
			turnRate = MathF.Abs( NormalizeAngle( Controller.EyeAngles.yaw - _prevEyeYaw ) ) / MathF.Max( 0.001f, Time.Delta );
			if ( turnRate > 45f )
			{
				float delta = NormalizeAngle( Controller.EyeAngles.yaw - _prevEyeYaw );
				// ky.pup maps turnright -> kyturnl.key (looks left on +yaw) and turnleft -> kyturnr.key (looks right on -yaw).
				submode = delta > 0f ? "turnright" : "turnleft";
				_turnHoldSubmode = submode;
				_turnHoldTimer = 0.10f;
			}
			else if ( _turnHoldTimer > 0f && !string.IsNullOrEmpty( _turnHoldSubmode ) )
			{
				_turnHoldTimer = MathF.Max( 0f, _turnHoldTimer - Time.Delta );
				submode = _turnHoldSubmode;
				turnRate = MathF.Max( turnRate, 120f );
			}
			else
			{
				_turnHoldSubmode = null;
				_turnHoldTimer = 0f;
				submode = "stand";
				if ( _idleCameraActive && _nextFidget )
				{
					var fidget = Game.Random.Int( 0, 1 ) == 0 ? "fidget" : "fidget2";
					if ( TriggerActionClip( fidget, 1.5f, allowModePrefix: true, isFidget: true ) )
					{
						_nextFidget = Game.Random.Float( 5f, 10f );
						_prevEyeYaw = Controller.EyeAngles.yaw;
						return;
					}
					_nextFidget = Game.Random.Float( 5f, 10f );
				}
			}
		}
		else if ( holdingPureStrafe || (!holdingForward && !holdingBackward && MathF.Abs( rightSpeed ) > MathF.Abs( forwardSpeed ) * 1.15f) )
		{
			_wasRunAnim = false;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;
			bool strafeLeft = holdingPureStrafe ? (Input.AnalogMove.y > 0f) : (rightSpeed < 0f);
			submode = strafeLeft ? "strafeleft" : "straferight";
			rate = Math.Clamp( horizSpeed / 180f, 0.5f, 2.0f );
		}
		else if ( !holdingForward && forwardSpeed < -10f )
		{
			_wasRunAnim = false;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;
			submode = "walkback";
			rate = Math.Clamp( horizSpeed / 150f, 0.5f, 2.0f );
		}
		else if ( _wasRunAnim ? horizSpeed >= 275f : horizSpeed >= 305f )
		{
			_wasRunAnim = true;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;
			submode = "run";
			rate = Math.Clamp( horizSpeed / 360f, 0.65f, 1.8f );
		}
		else
		{
			_wasRunAnim = false;
			_turnHoldSubmode = null;
			_turnHoldTimer = 0f;
			submode = "walk";
			rate = Math.Clamp( horizSpeed / 185f, 0.5f, 1.75f );
		}

		_prevEyeYaw = Controller.EyeAngles.yaw;

		var resolved = ResolveModeClip( mode, baseMode, submode );

		if ( submode == "turnleft" || submode == "turnright" )
		{
			float targetFps = Math.Clamp( turnRate * 0.045f, 6.5f, 13.5f );
			float targetCycleSec = 8f / targetFps;
			float bakedDur = GetCachedClipDuration( resolved );
			rate = bakedDur > 0.01f
				? Math.Clamp( bakedDur / targetCycleSec, 0.10f, 1.5f )
				: Math.Clamp( turnRate / 300f, 0.25f, 0.85f );
		}
		else if ( submode == "strafeleft" || submode == "straferight" )
		{
			float resolvedDur = GetCachedClipDuration( resolved );
			float baseDur = GetCachedClipDuration( submode );
			if ( baseDur > 0.05f && resolvedDur > baseDur * 1.35f )
				rate *= resolvedDur / baseDur;
		}

		if ( crouchTransitionStarted )
			StartPostureBlend( targetCrouch );

		SyncClipToMannequin( resolved, loop, rate, restart: forceRestart, allowNativeBlend: !crouchTransitionStarted && !_postureBlendActive );
	}

	private float GetCameraDuckFraction()
	{
		if ( !Controller.IsValid() )
			return 0f;

		float standingEye = Controller.BodyHeight - Controller.EyeDistanceFromTop;
		float duckedEye = Controller.DuckedHeight - (Controller.DuckedEyeDistanceFromTop ?? Controller.EyeDistanceFromTop);
		float span = standingEye - duckedEye;
		if ( span <= 0.1f )
			return Controller.IsDucking ? 1f : 0f;

		float eyeZ = Controller.EyePosition.z - Controller.WorldPosition.z;
		return Math.Clamp( (standingEye - eyeZ) / span, 0f, 1f );
	}

	private void ApplyProxyState()
	{
		if ( !Mannequin.IsValid() )
			return;

		if ( _bodyRoot.IsValid() )
			_bodyRoot.WorldRotation = Rotation.FromYaw( Mannequin.SyncedBodyYaw );

		if ( _bodyVisual.IsValid() && Mannequin.SyncedVisualLocalZ > 1f )
			_bodyVisual.LocalPosition = Vector3.Up * Mannequin.SyncedVisualLocalZ;

		if ( _bodyRenderer.IsValid() )
		{
			_bodyRenderer.BodyGroups = Mannequin.SyncedHideRightHand ? 1UL : ulong.MaxValue;
			bool restart = _appliedClipSerial != Mannequin.SyncedClipSerial;
			if ( restart || !_currentClip.Equals( Mannequin.SyncedClip, StringComparison.OrdinalIgnoreCase ) || _appliedLoop != Mannequin.SyncedClipLoop )
			{
				_appliedClipSerial = Mannequin.SyncedClipSerial;
				_appliedLoop = Mannequin.SyncedClipLoop;
				PlayClipOnRenderer( Mannequin.SyncedClip, Mannequin.SyncedClipLoop, Mannequin.SyncedClipRate, restart );
			}
			else
			{
				_bodyRenderer.Sequence.Blending = Mannequin.SyncedClipRate > 0.01f;
				_bodyRenderer.PlaybackRate = Mannequin.SyncedClipRate <= 0.01f ? 0.0001f : Mannequin.SyncedClipRate;
			}
		}

		if ( _appliedUpperSerial != Mannequin.SyncedUpperSerial )
		{
			_appliedUpperSerial = Mannequin.SyncedUpperSerial;
			if ( !string.IsNullOrWhiteSpace( Mannequin.SyncedUpperClip ) )
				StartUpperBodyOverlay( Mannequin.SyncedUpperClip, 0.2f, Mannequin.SyncedUpperHold, syncToMannequin: false );
			else
				ClearUpperBodyOverlay( syncToMannequin: false );
		}
		else if ( string.IsNullOrWhiteSpace( Mannequin.SyncedUpperClip ) && _upperKey is not null && !_upperFadingOut )
		{
			ClearUpperBodyOverlay( syncToMannequin: false );
		}

		UpdateUpperBodyOverlay( isProxy: true );
		UpdateAimPitchOverlay( isProxy: true );
	}

	/// <summary>
	/// Tracks the JKDF2 thing origin against the water sectors for owner and proxies alike: splash sprite on
	/// entering and leaving (kyle.cog +watersplash2), enter/exit sounds, bubbles, the surface jump and breath.
	/// </summary>
	private void UpdateWaterState( bool isProxy )
	{
		UpdateSwimPose( isProxy );
		var origin = Controller.WorldPosition + Vector3.Up * OriginHeight;
		bool inWater = SithWaterVolume.IsUnderwater( Scene, origin );

		if ( !_waterStateInit )
		{
			// Spawning or possessing inside water makes no splash, as for freshly created JKDF2 things.
			_waterStateInit = true;
			_inWater = inWater;
			_lastWaterOrigin = origin;
			_lastWaterVelocity = Controller.Velocity;
			_nextBubbles = 4f + Game.Random.Float( 0f, 5f );
		}

		if ( inWater != _inWater )
		{
			_inWater = inWater;
			var splashPos = SithWaterVolume.TryFindCrossing( Scene, _lastWaterOrigin, origin, out var crossing, out _ ) ? crossing : origin;
			SithWaterVolume.SpawnSplash( Scene, splashPos, actor: true );

			if ( !isProxy )
			{
				// sithThing_EnterWater / ExitWater pick the slow variants from the speed before the move.
				var vel = _lastWaterVelocity;
				if ( inWater )
					PlayWaterSound( vel.z > -300f ? "enterwaterslow" : "enterwater", "enterwater" );
				else
					PlayWaterSound( vel.Length < 300f ? "exitwaterslow" : "exitwater", "exitwater" );
			}

			_nextBubbles = 4f + Game.Random.Float( 0f, 5f );
		}

		_lastWaterOrigin = origin;
		_lastWaterVelocity = Controller.Velocity;

		bool atSurface = inWater && (isProxy || !_sithSwimMode.IsValid()
			? SithWaterVolume.TryGetDepthBelowSurface( Scene, origin, 20f, out _ )
			: _sithSwimMode.OnSurface);
		bool submerged = inWater && !atSurface && !IsDead;

		if ( !isProxy && _sithSwimMode.IsValid() && _appliedSurfaceJumpSerial != _sithSwimMode.SurfaceJumpSerial )
		{
			_appliedSurfaceJumpSerial = _sithSwimMode.SurfaceJumpSerial;
			CancelFidgetIfActive();
			PlaySoundEvent( "jumpwater" );
		}

		// kyle.cog timer: bubbles every 4 + 5 * rand seconds in multiplayer while submerged.
		if ( submerged && _nextBubbles )
		{
			_nextBubbles = 4f + Game.Random.Float( 0f, 5f );
			SithWaterVolume.SpawnBubbles( Scene, origin );
		}

		UpdateBreath( isProxy, submerged, origin );
	}

	/// <summary>
	/// sithActor_Update: 20 s of air, then 10 drowning damage every 2 s. Surfacing after 18 s gasps, after 10 s breathes.
	/// The host deals the damage; the owner plays the sounds.
	/// </summary>
	private void UpdateBreath( bool isProxy, bool submerged, Vector3 origin )
	{
		if ( IsDead )
		{
			_breathSeconds = 0f;
			return;
		}

		if ( submerged )
		{
			_breathSeconds += Time.Delta;
			if ( _breathSeconds <= 20f )
				return;

			_breathSeconds -= 2f;
			SithWaterVolume.SpawnBubbles( Scene, origin );

			// The drowning sound comes back through the hurt feedback, so the killing tick can play "drowned" instead.
			if ( Networking.IsHost )
			{
				foreach ( var target in Controller.Components.GetAll<Component.IDamageable>() )
				{
					var info = new DamageInfo( 10f, Controller.GameObject, Controller.GameObject ) { Position = origin };
					info.Tags.Add( "drown" );
					target.OnDamage( info );
					break;
				}
			}

			return;
		}

		if ( _breathSeconds <= 0f )
			return;

		if ( !isProxy )
		{
			if ( _breathSeconds > 18f )
				PlaySoundEvent( "gasp" );
			else if ( _breathSeconds > 10f )
				PlaySoundEvent( "breath" );
		}

		_breathSeconds = 0f;
	}

	/// <summary>
	/// JKDF2 collides a thing as a sphere around its origin, and the swim animations lie flat around that origin.
	/// While swimming the controller body shrinks to a short hull centred on the origin instead of the standing
	/// hull that hangs below it; the origin itself stays where it is in the world on both transitions.
	/// </summary>
	private void UpdateSwimPose( bool isProxy )
	{
		bool want = isProxy
			? Mannequin.IsValid() && IsSwimClip( Mannequin.SyncedClip )
			: Controller.Mode is SithMoveModeSwim;
		if ( want == _swimPose )
			return;

		float shift = _baseVisualLocalZ - SwimBodyHeight * 0.5f;
		if ( want )
		{
			_swimPose = true;
			Controller.BodyHeight = SwimBodyHeight;
			Controller.DuckedHeight = SwimBodyHeight;
			Controller.EyeDistanceFromTop = SwimEyeDistanceFromTop;
			Controller.DuckedEyeDistanceFromTop = SwimEyeDistanceFromTop;

			if ( !isProxy )
				Controller.WorldPosition += Vector3.Up * shift;
		}
		else
		{
			if ( !isProxy )
			{
				// Put the feet back under the origin, stopping at any floor that is closer than that.
				var feet = Controller.WorldPosition;
				var tr = Controller.TraceBody( feet, feet - Vector3.Up * shift );
				float drop = tr.Hit && !tr.StartedSolid ? MathF.Max( 0f, tr.Distance - 0.5f ) : tr.StartedSolid ? 0f : shift;
				Controller.WorldPosition = feet - Vector3.Up * drop;
			}

			_swimPose = false;
			Controller.BodyHeight = 72f;
			Controller.DuckedHeight = 50f;
			Controller.EyeDistanceFromTop = 9f;
			Controller.DuckedEyeDistanceFromTop = 8f;
		}

		if ( !isProxy )
		{
			if ( _sithSwimMode.IsValid() )
				_sithSwimMode.OriginHeight = OriginHeight;

			_visualLocalZ = OriginHeight;
			if ( _bodyVisual.IsValid() )
				_bodyVisual.LocalPosition = Vector3.Up * _visualLocalZ;
			if ( Mannequin.IsValid() )
				Mannequin.SyncedVisualLocalZ = _visualLocalZ;
		}
	}

	private static bool IsSwimClip( string clip )
	{
		return clip is not null && (clip.StartsWith( "m3_", StringComparison.OrdinalIgnoreCase )
			|| clip.StartsWith( "m4_", StringComparison.OrdinalIgnoreCase )
			|| clip.StartsWith( "m5_", StringComparison.OrdinalIgnoreCase ));
	}

	private static readonly List<SoundHandle> _activeSounds = new();

	/// <summary>
	/// The sandbox Player plays its own "damage_taken_*" sounds for the local player with no way to opt out.
	/// JK characters have their own hurt sounds, so those are cut as soon as they show up.
	/// </summary>
	private void MuteSandboxDamageSounds()
	{
		_activeSounds.Clear();
		SoundHandle.GetActive( _activeSounds );
		foreach ( var handle in _activeSounds )
		{
			if ( handle.Name is { } name && name.Contains( "damage_taken", StringComparison.OrdinalIgnoreCase ) )
			{
				handle.Volume = 0f;
				handle.Stop( 0f );
			}
		}

		_activeSounds.Clear();
	}

	private void PlayWaterSound( string eventName, string fallbackEvent )
	{
		if ( !PlaySoundEvent( eventName ) )
			PlaySoundEvent( fallbackEvent );
	}

	private void UpdateLandingCameraSpring()
	{
		if ( _landCamOffsetZ == 0f && _landCamVelZ == 0f )
			return;

		float dt = MathF.Min( Time.Delta, 0.05f );
		float accel = -484f * _landCamOffsetZ - 44f * _landCamVelZ;
		_landCamVelZ += accel * dt;
		_landCamOffsetZ = Math.Clamp( _landCamOffsetZ + _landCamVelZ * dt, -8f, 4f );

		if ( MathF.Abs( _landCamOffsetZ ) < 0.01f && MathF.Abs( _landCamVelZ ) < 0.05f )
		{
			_landCamOffsetZ = 0f;
			_landCamVelZ = 0f;
		}
	}

	private void UpdateAimPitchOverlay( bool isProxy )
	{
		float pitch = isProxy
			? (Mannequin.IsValid() ? Mannequin.SyncedAimPitch : 0f)
			: Math.Clamp( Controller.EyeAngles.pitch, -65f, 65f );

		if ( !isProxy && Mannequin.IsValid() )
			Mannequin.SyncedAimPitch = (_idleCameraActive || IsDead) ? 0f : pitch;

		if ( IsDead || (!isProxy && _idleCameraActive) || _model3do is null || _aimPitchBones.Count == 0 || MathF.Abs( pitch ) < 0.25f )
		{
			ClearAimPitchOverlay();
			return;
		}

		var baseKey = !_postureBlendActive ? GetCachedBaseKey() : null;
		float baseFrame = baseKey is not null ? ComputeKeyFrameForSequence( baseKey ) : 0f;
		float scale = Mannequin?.ContentMount?.UnitScale ?? 400f;

		if ( _postureBlendActive )
		{
			_aimBlendActive = false;
			_aimLastClip = _currentClip;
		}
		else if ( _aimPitchApplied && !string.IsNullOrEmpty( _aimLastClip ) && !string.Equals( _aimLastClip, _currentClip, StringComparison.OrdinalIgnoreCase ) )
		{
			_aimBlendFromTx.Clear();
			foreach ( var kv in _aimLastUnpitchedTx )
				_aimBlendFromTx[kv.Key] = kv.Value;

			_aimBlendElapsed = 0f;
			_aimBlendActive = _aimBlendFromTx.Count > 0;
		}

		_aimLastClip = _currentClip;

		if ( _aimBlendActive )
		{
			_aimBlendElapsed += Time.Delta;
			if ( _aimBlendElapsed >= AimClipBlendSeconds )
				_aimBlendActive = false;
		}

		float blendU = _aimBlendActive ? Math.Clamp( _aimBlendElapsed / AimClipBlendSeconds, 0f, 1f ) : 1f;
		float blendT = _aimBlendActive ? blendU * blendU * (3f - 2f * blendU) : 1f;

		foreach ( var (nodeIdx, boneGo, weight) in _aimPitchBones )
		{
			if ( !boneGo.IsValid() || (uint)nodeIdx >= (uint)_model3do.HierarchyNodes.Length )
				continue;

			bool ownedByOtherPass = _postureBlendActive || (_upperKey is not null && _upperBoneIndices.Contains( nodeIdx ));
			var baseTx = ownedByOtherPass
				? boneGo.LocalTransform
				: EvaluateBoneTransformFromKey( baseKey, nodeIdx, baseFrame, scale );

			if ( !ownedByOtherPass && _aimBlendActive && _aimBlendFromTx.TryGetValue( nodeIdx, out var fromTx ) )
			{
				baseTx = new Transform(
					Vector3.Lerp( fromTx.Position, baseTx.Position, blendT ),
					Rotation.Slerp( fromTx.Rotation, baseTx.Rotation, blendT ),
					baseTx.Scale );
			}

			_aimLastUnpitchedTx[nodeIdx] = baseTx;

			var pitchedRot = baseTx.Rotation * Rotation.FromPitch( pitch * weight );
			boneGo.Flags |= GameObjectFlags.ProceduralBone;
			boneGo.LocalTransform = new Transform( baseTx.Position, pitchedRot, baseTx.Scale );
		}

		_aimPitchApplied = true;
	}

	private void ClearAimPitchOverlay()
	{
		_aimLastClip = null;
		_aimBlendActive = false;
		_aimLastUnpitchedTx.Clear();
		_aimBlendFromTx.Clear();

		if ( !_aimPitchApplied )
			return;

		foreach ( var (nodeIdx, boneGo, _) in _aimPitchBones )
		{
			if ( !boneGo.IsValid() )
				continue;

			if ( _postureBlendActive || (_upperKey is not null && _upperBoneIndices.Contains( nodeIdx )) )
				continue;

			boneGo.Flags &= ~GameObjectFlags.ProceduralBone;
		}

		_aimPitchApplied = false;
	}

	private void UpdateOwnerIdleState()
	{
		if ( !Controller.IsValid() || IsDead )
		{
			_idleElapsed = 0f;
			_idleCameraActive = false;
			CancelFidgetIfActive();
			return;
		}

		bool hasInput = HasAnyPlayerInput();
		bool immobile = Controller.IsOnGround && !Controller.IsSwimming && Controller.Velocity.WithZ( 0f ).Length <= 10f;

		if ( hasInput || !immobile || !Controller.UseInputControls || !Controller.UseCameraControls )
		{
			_idleElapsed = 0f;
			_idleCameraActive = false;
			CancelFidgetIfActive();
			return;
		}

		_idleElapsed += Time.Delta;
		float delay = MathF.Max( 0.5f, IdleCameraDelay );
		if ( !_idleCameraActive && _idleElapsed >= delay )
		{
			_idleCameraActive = true;
			// Start 45 deg rotated from character facing, matching OpenJKDF2 sithCamera.c:182-189.
			_idleOrbitYaw = NormalizeAngle( _bodyYaw + 135f );
			_idleCamDist = IdleCameraDistance;
			_nextFidget = Game.Random.Float( 1.0f, 3.0f );
		}

		if ( _idleCameraActive )
			_idleOrbitYaw = NormalizeAngle( _idleOrbitYaw + Time.Delta * IdleOrbitDegPerSec );
	}

	private bool HasAnyPlayerInput()
	{
		bool angleChanged = false;
		if ( Controller.IsValid() )
		{
			var eye = Controller.EyeAngles;
			if ( _idleEyeAnglesInit )
			{
				angleChanged = MathF.Abs( NormalizeAngle( eye.yaw - _idleLastEyeAngles.yaw ) ) > 0.05f
					|| MathF.Abs( eye.pitch - _idleLastEyeAngles.pitch ) > 0.05f;
			}
			_idleLastEyeAngles = eye;
			_idleEyeAnglesInit = true;
		}

		if ( angleChanged )
			return true;

		if ( Input.AnalogMove.LengthSquared > 0.0001f
			|| MathF.Abs( Input.AnalogLook.pitch ) > 0.01f
			|| MathF.Abs( Input.AnalogLook.yaw ) > 0.01f )
			return true;

		if ( Input.Down( "jump" ) || Input.Down( "duck" ) || Input.Down( "run" ) || Input.Down( "walk" )
			|| Input.Down( "attack1" ) || Input.Down( "attack2" ) || Input.Down( "reload" )
			|| Input.Down( "use" ) || Input.Down( "flashlight" )
			|| Input.Down( "slot1" ) || Input.Down( "slot2" ) || Input.Down( "slot3" )
			|| Input.Down( "slot4" ) || Input.Down( "slot5" ) )
			return true;

		if ( Controller.IsValid() && !string.IsNullOrWhiteSpace( Controller.UseButton ) && Input.Down( Controller.UseButton ) )
			return true;

		return false;
	}

	private void CancelFidgetIfActive()
	{
		if ( !_isFidgetAction )
			return;

		_isFidgetAction = false;
		_actionUntil = 0f;
		_actionClip = null;
		_actionHold = false;
		_actionCanDecouple = false;
	}

	private bool TriggerActionClip( string clipName, float minDuration, bool allowModePrefix, bool holdLastFrame = false, float? maxDuration = null, bool upperBody = false, bool isFidget = false )
	{
		if ( !_bodyRenderer.IsValid() || _bodyRenderer.Model is null )
			return false;

		if ( !isFidget )
		{
			CancelFidgetIfActive();
			_idleElapsed = 0f;
			_idleCameraActive = false;
		}

		var activeWeapon = GetActiveWeapon();
		int baseMode = GetBaseArmedMode( activeWeapon );
		int mode = Controller.IsSwimming ? baseMode + 3 : baseMode;

		string resolved = allowModePrefix
			? ResolveModeClip( mode, baseMode, clipName )
			: FindAnimationName( clipName );

		// If the session model cache predates newly added extra clips (e.g. saber_stand1/2), try exact clip name via keyframe overlay.
		if ( string.IsNullOrWhiteSpace( resolved ) && !allowModePrefix && !string.IsNullOrWhiteSpace( clipName ) )
		{
			if ( StartUpperBodyOverlay( clipName, minDuration, holdLastFrame, syncToMannequin: true ) )
				return true;
			resolved = FindAnimationName( clipName == "saber_stand2" ? "saber_quick2" : "saber_quick1" );
		}

		if ( string.IsNullOrWhiteSpace( resolved ) )
			return false;

		bool decouple = upperBody && !Controller.IsSwimming && !IsDead &&
			(Controller.IsDucking || Controller.Velocity.WithZ( 0f ).Length > 12f);
		if ( decouple && StartUpperBodyOverlay( resolved, minDuration, holdLastFrame, syncToMannequin: true ) )
			return true;

		ClearUpperBodyOverlay( syncToMannequin: true );

		bool played = PlayClipOnRenderer( resolved, loop: false, rate: 1f, restart: true );
		if ( !played )
			return false;

		float dur = _bodyRenderer.Sequence.Duration > 0.05f ? _bodyRenderer.Sequence.Duration : minDuration;
		float actionDur = MathF.Max( minDuration, dur );
		if ( maxDuration.HasValue )
			actionDur = MathF.Min( actionDur, maxDuration.Value );

		_actionUntil = actionDur;
		_actionClip = resolved;
		_actionHold = holdLastFrame;
		_actionCanDecouple = upperBody;
		_isFidgetAction = isFidget;

		if ( Mannequin.IsValid() )
		{
			Mannequin.SyncedClip = resolved;
			Mannequin.SyncedClipLoop = false;
			Mannequin.SyncedClipRate = 1f;
			Mannequin.SyncedClipSerial++;
		}

		return true;
	}

	private void UpdateOwnerVisualGrounding()
	{
		if ( !_bodyVisual.IsValid() || !_bodyRenderer.IsValid() )
			return;

		float targetZ = OriginHeight;
		if ( (_wasTargetCrouch || _postureBlendActive || Controller.IsDucking) && Controller.IsOnGround && !Controller.IsSwimming && !IsDead )
		{
			bool haveFeet = false;
			Vector3 lfPos = default;
			Vector3 rfPos = default;

			if ( _postureBlendActive && _lfootBoneGo.IsValid() && _rfootBoneGo.IsValid() )
			{
				lfPos = _lfootBoneGo.WorldPosition;
				rfPos = _rfootBoneGo.WorldPosition;
				haveFeet = true;
			}
			else if ( _bodyRenderer.TryGetBoneTransform( "k_lfoot", out var lf ) &&
				_bodyRenderer.TryGetBoneTransform( "k_rfoot", out var rf ) )
			{
				lfPos = lf.Position;
				rfPos = rf.Position;
				haveFeet = true;
			}

			if ( haveFeet )
			{
				var visualWorld = _bodyVisual.WorldTransform;
				float lfLocalZ = visualWorld.PointToLocal( lfPos ).z;
				float rfLocalZ = visualWorld.PointToLocal( rfPos ).z;
				float minFootLocalZ = MathF.Min( lfLocalZ, rfLocalZ );
				float soleOffset = MathF.Max( _footSoleOffset, 2.6f );
				targetZ = Math.Clamp( -(minFootLocalZ - soleOffset), 16f, _baseVisualLocalZ );
			}
		}

		float lerpAlpha = _postureBlendActive ? 1f : Math.Clamp( Time.Delta * 32f, 0f, 1f );
		_visualLocalZ = _visualLocalZ.LerpTo( targetZ, lerpAlpha );
		_bodyVisual.LocalPosition = Vector3.Up * _visualLocalZ;
		if ( Mannequin.IsValid() )
			Mannequin.SyncedVisualLocalZ = _visualLocalZ;
	}

	private void StartPostureBlend( bool toCrouch )
	{
		if ( _model3do is null || _allBones.Count == 0 || !_bodyRenderer.IsValid() )
			return;

		var fromKey = GetKeyForClip( _currentClip );
		if ( fromKey is null || fromKey.FrameCount <= 0 || fromKey.Nodes.Length == 0 )
			return;

		_postureFromKey = fromKey;
		_postureFromFrame = ComputeKeyFrameForSequence( fromKey );
		_postureFromRate = _currentRate;
		_postureFromDuration = _bodyRenderer.Sequence.Duration;
		_postureFromLoop = _bodyRenderer.Sequence.Looping;
		_postureBlendElapsed = 0f;
		_postureBlendDuration = Controller.IsValid()
			? Math.Clamp( toCrouch ? Controller.DuckDuration : Controller.UnduckDuration, 0.09f, 0.16f )
			: 0.10f;
		_postureBlendActive = true;
	}

	private void UpdatePostureBlend()
	{
		if ( !_postureBlendActive || _postureFromKey is null || _model3do is null || _allBones.Count == 0 )
			return;

		_postureBlendElapsed += Time.Delta;
		if ( _postureBlendElapsed >= _postureBlendDuration )
		{
			ClearPostureBlend();
			return;
		}

		if ( _postureFromRate > 0.01f && _postureFromKey.FrameCount > 1 )
		{
			float fromCycleFrames = _postureFromKey.FrameCount - 1;
			float fromDur = _postureFromDuration > 0.02f
				? _postureFromDuration
				: fromCycleFrames / (_postureFromKey.Fps > 0f ? _postureFromKey.Fps : 15f);
			_postureFromFrame += Time.Delta * _postureFromRate / fromDur * fromCycleFrames;
			_postureFromFrame = _postureFromLoop
				? _postureFromFrame % fromCycleFrames
				: Math.Clamp( _postureFromFrame, 0f, fromCycleFrames );
		}

		var toKey = GetCachedBaseKey();
		float toFrame = ComputeKeyFrameForSequence( toKey );
		float scale = Mannequin?.ContentMount?.UnitScale ?? 400f;
		float u = Math.Clamp( _postureBlendElapsed / _postureBlendDuration, 0f, 1f );
		float t = u * u * (3f - 2f * u);

		foreach ( var (nodeIdx, boneGo) in _allBones )
		{
			if ( !boneGo.IsValid() || (uint)nodeIdx >= (uint)_model3do.HierarchyNodes.Length )
				continue;

			var fromTx = EvaluateBoneTransformFromKey( _postureFromKey, nodeIdx, _postureFromFrame, scale );
			var toTx = EvaluateBoneTransformFromKey( toKey, nodeIdx, toFrame, scale );
			boneGo.Flags |= GameObjectFlags.ProceduralBone;
			boneGo.LocalTransform = new Transform(
				Vector3.Lerp( fromTx.Position, toTx.Position, t ),
				Rotation.Slerp( fromTx.Rotation, toTx.Rotation, t ),
				toTx.Scale );
		}
	}

	private void ClearPostureBlend()
	{
		foreach ( var (nodeIdx, boneGo) in _allBones )
		{
			if ( !boneGo.IsValid() )
				continue;

			if ( _upperKey is not null && _upperBoneIndices.Contains( nodeIdx ) )
				continue;

			boneGo.Flags &= ~GameObjectFlags.ProceduralBone;
		}

		_postureBlendActive = false;
		_postureFromKey = null;
	}

	private bool StartUpperBodyOverlay( string resolvedClip, float minDuration, bool holdLastFrame, bool syncToMannequin, float initialTime = 0f, float? initialWeight = null )
	{
		if ( string.IsNullOrWhiteSpace( resolvedClip ) || _model3do is null || _upperBones.Count == 0 || !Mannequin.IsValid() )
			return false;

		var mount = Mannequin.ContentMount;
		var keyFileName = mount?.ResolveClipKeyFileName( Mannequin.Model3do, resolvedClip );
		var key = !string.IsNullOrWhiteSpace( keyFileName ) ? mount.TryLoadKeyframe( keyFileName ) : null;
		if ( key is null || key.FrameCount <= 0 || key.Nodes.Length == 0 )
			return false;

		bool wasActive = _upperKey is not null && _upperWeight > 0.001f;
		float fps = key.Fps > 0f ? key.Fps : 15f;
		float keyDur = MathF.Max( (key.FrameCount - 1) / fps, 1f / fps );
		_upperKey = key;
		_upperClipName = resolvedClip;
		_upperTime = MathF.Max( 0f, initialTime );
		_upperDuration = MathF.Max( minDuration, keyDur );
		_upperHold = holdLastFrame;
		_upperFadingOut = false;
		if ( initialWeight.HasValue )
			_upperWeight = Math.Clamp( initialWeight.Value, 0f, 1f );
		else if ( !wasActive )
			_upperWeight = 0f;

		if ( syncToMannequin && Mannequin.IsValid() )
		{
			Mannequin.SyncedUpperClip = resolvedClip;
			Mannequin.SyncedUpperHold = holdLastFrame;
			Mannequin.SyncedUpperSerial++;
		}

		ApplyUpperBodyOverlayPose();
		return true;
	}

	private void UpdateUpperBodyOverlay( bool isProxy )
	{
		if ( _upperKey is null )
			return;

		if ( _upperFadingOut )
		{
			_upperWeight = MathF.Max( 0f, _upperWeight - Time.Delta / UpperFadeOutSeconds );
			if ( _upperWeight <= 0.001f )
			{
				FinishClearUpperBodyOverlay( syncToMannequin: !isProxy );
				return;
			}

			ApplyUpperBodyOverlayPose();
			return;
		}

		if ( _upperWeight < 1f )
			_upperWeight = MathF.Min( 1f, _upperWeight + Time.Delta / UpperFadeInSeconds );

		_upperTime += Time.Delta;
		bool stillHolding = _upperHold && (isProxy
			? (Mannequin.IsValid() && Mannequin.SyncedUpperHold)
			: (Input.Down( "attack1" ) || Input.Down( "attack2" )));

		if ( _upperTime >= _upperDuration )
		{
			if ( stillHolding )
			{
				_upperTime = _upperDuration;
			}
			else
			{
				ClearUpperBodyOverlay( syncToMannequin: !isProxy );
				return;
			}
		}

		ApplyUpperBodyOverlayPose();
	}

	private KeyFile GetKeyForClip( string clipName )
	{
		if ( string.IsNullOrWhiteSpace( clipName ) || !Mannequin.IsValid() )
			return null;

		var mount = Mannequin.ContentMount;
		var keyName = mount?.ResolveClipKeyFileName( Mannequin.Model3do, clipName );
		return !string.IsNullOrWhiteSpace( keyName ) ? mount.TryLoadKeyframe( keyName ) : null;
	}

	private KeyFile GetCachedBaseKey()
	{
		if ( string.IsNullOrWhiteSpace( _currentClip ) || !Mannequin.IsValid() )
			return null;

		if ( string.Equals( _cachedBaseKeyClip, _currentClip, StringComparison.OrdinalIgnoreCase ) && _cachedBaseKey is not null )
			return _cachedBaseKey;

		_cachedBaseKey = GetKeyForClip( _currentClip );
		_cachedBaseKeyClip = _currentClip;
		return _cachedBaseKey;
	}

	private float ComputeKeyFrameForSequence( KeyFile key )
	{
		if ( key is null || key.FrameCount <= 1 || !_bodyRenderer.IsValid() )
			return 0f;

		float norm = _bodyRenderer.Sequence.TimeNormalized;
		if ( _bodyRenderer.Sequence.Looping )
			norm -= MathF.Floor( norm );
		else
			norm = Math.Clamp( norm, 0f, 1f );

		return Math.Clamp( norm * (key.FrameCount - 1), 0f, key.FrameCount - 1 );
	}

	private Transform EvaluateBoneTransformFromKey( KeyFile key, int nodeIdx, float frame, float scale )
	{
		var node = _model3do.HierarchyNodes[nodeIdx];
		var bindPos = node?.Position ?? Vector3.Zero;
		var bindRot = node?.Rotation ?? Vector3.Zero;
		if ( key is null || key.Nodes.Length == 0 )
			return SithMount.ToSboxTransform( SithMatrix34.Build( bindRot, bindPos ), scale );

		var (pos, rot) = key.EvaluateNode( nodeIdx, frame, bindPos, bindRot );
		return SithMount.ToSboxTransform( SithMatrix34.Build( rot, pos ), scale );
	}

	private void ApplyUpperBodyOverlayPose()
	{
		if ( _upperKey is null || _model3do is null || _upperBones.Count == 0 )
			return;

		float fps = _upperKey.Fps > 0f ? _upperKey.Fps : 15f;
		float frame = Math.Clamp( _upperTime * fps, 0f, Math.Max( 0, _upperKey.FrameCount - 1 ) );
		float scale = Mannequin?.ContentMount?.UnitScale ?? 400f;
		bool useHipRootPos = (Controller.IsValid() && Controller.IsDucking || _wasTargetCrouch) && _hipBoneGo.IsValid();
		var hipLocalPos = useHipRootPos ? _hipBoneGo.LocalPosition : Vector3.Zero;

		var baseKey = (_upperWeight < 0.999f && !_postureBlendActive) ? GetCachedBaseKey() : null;
		float baseFrame = baseKey is not null ? ComputeKeyFrameForSequence( baseKey ) : 0f;

		foreach ( var (nodeIdx, boneGo) in _upperBones )
		{
			if ( !boneGo.IsValid() || (uint)nodeIdx >= (uint)_model3do.HierarchyNodes.Length )
				continue;

			var upperTx = EvaluateBoneTransformFromKey( _upperKey, nodeIdx, frame, scale );
			if ( nodeIdx == 1 && useHipRootPos )
				upperTx.Position = hipLocalPos;

			Transform finalTx = upperTx;
			if ( _upperWeight < 0.999f )
			{
				var baseTx = _postureBlendActive
					? boneGo.LocalTransform
					: EvaluateBoneTransformFromKey( baseKey, nodeIdx, baseFrame, scale );

				if ( nodeIdx == 1 && useHipRootPos )
					baseTx.Position = hipLocalPos;

				finalTx = new Transform(
					Vector3.Lerp( baseTx.Position, upperTx.Position, _upperWeight ),
					Rotation.Slerp( baseTx.Rotation, upperTx.Rotation, _upperWeight ),
					upperTx.Scale );
			}

			boneGo.Flags |= GameObjectFlags.ProceduralBone;
			boneGo.LocalTransform = finalTx;
		}
	}

	private void ClearUpperBodyOverlay( bool syncToMannequin, bool immediate = false )
	{
		if ( _upperKey is null )
		{
			FinishClearUpperBodyOverlay( syncToMannequin );
			return;
		}

		if ( immediate || _upperWeight <= 0.001f )
		{
			FinishClearUpperBodyOverlay( syncToMannequin );
			return;
		}

		_upperFadingOut = true;
		_upperHold = false;
		if ( syncToMannequin && Mannequin.IsValid() )
		{
			Mannequin.SyncedUpperClip = null;
			Mannequin.SyncedUpperHold = false;
		}
	}

	private void FinishClearUpperBodyOverlay( bool syncToMannequin )
	{
		foreach ( var (_, boneGo) in _upperBones )
		{
			if ( boneGo.IsValid() )
				boneGo.Flags &= ~GameObjectFlags.ProceduralBone;
		}

		_upperKey = null;
		_upperClipName = null;
		_upperHold = false;
		_upperWeight = 0f;
		_upperFadingOut = false;

		if ( syncToMannequin && Mannequin.IsValid() )
		{
			Mannequin.SyncedUpperClip = null;
			Mannequin.SyncedUpperHold = false;
		}
	}

	private void SyncClipToMannequin( string clipName, bool loop, float rate, bool restart, bool allowNativeBlend = true )
	{
		PlayClipOnRenderer( clipName, loop, rate, restart, allowNativeBlend );

		if ( Mannequin.IsValid() )
		{
			Mannequin.SyncedClip = _currentClip;
			Mannequin.SyncedClipLoop = loop;
			Mannequin.SyncedClipRate = rate;
			Mannequin.SyncedBodyYaw = _bodyYaw;
			if ( restart )
				Mannequin.SyncedClipSerial++;
		}
	}

	private string ResolveModeClip( int mode, int baseMode, string submode )
	{
		// ky.pup swim modes: 4 (gun) and 5 (saber) are BasedOn=3 (unarmed swimming), which is BasedOn=0.
		// Never fall back to the dry armed mode here, or a swimmer with a gun plays the land walk.
		if ( mode >= 3 )
		{
			if ( FindAnimationName( $"m{mode}_{submode}" ) is { } swimExact )
				return swimExact;

			if ( mode != 3 && FindAnimationName( $"m3_{submode}" ) is { } swimBase )
				return swimBase;

			return FindAnimationName( submode ) ?? FindAnimationName( "m3_stand" ) ?? FindAnimationName( "stand" ) ?? "stand";
		}

		if ( mode > 0 && FindAnimationName( $"m{mode}_{submode}" ) is { } exactModeClip )
			return exactModeClip;

		if ( baseMode > 0 && baseMode != mode && FindAnimationName( $"m{baseMode}_{submode}" ) is { } baseModeClip )
			return baseModeClip;

		if ( FindAnimationName( submode ) is { } fallback )
			return fallback;

		if ( mode > 0 && FindAnimationName( $"m{mode}_stand" ) is { } modeStand )
			return modeStand;

		if ( baseMode > 0 && FindAnimationName( $"m{baseMode}_stand" ) is { } baseStand )
			return baseStand;

		return FindAnimationName( "stand" ) ?? "stand";
	}

	private string FindAnimationName( string clipName )
	{
		if ( !_bodyRenderer.IsValid() || _bodyRenderer.Model is null || string.IsNullOrWhiteSpace( clipName ) )
			return null;

		foreach ( var name in _bodyRenderer.Model.AnimationNames )
		{
			if ( name.Equals( clipName, StringComparison.OrdinalIgnoreCase ) )
				return name;
		}

		return null;
	}

	private bool PlayClipOnRenderer( string clipName, bool loop, float rate, bool restart, bool allowNativeBlend = true )
	{
		if ( !_bodyRenderer.IsValid() || _bodyRenderer.Model is null || string.IsNullOrWhiteSpace( clipName ) )
			return false;

		bool paused = rate <= 0.01f;
		float effectiveRate = paused ? 0.0001f : rate;

		if ( !restart && _currentClip.Equals( clipName, StringComparison.OrdinalIgnoreCase ) && _bodyRenderer.Sequence.Looping == loop )
		{
			_bodyRenderer.Sequence.Blending = allowNativeBlend && !paused;
			_bodyRenderer.PlaybackRate = effectiveRate;
			_currentRate = rate;
			return true;
		}

		var resolved = FindAnimationName( clipName );
		if ( resolved is null )
			return false;

		_bodyRenderer.UseAnimGraph = false;
		_bodyRenderer.Sequence.Name = resolved;
		if ( restart || !_currentClip.Equals( resolved, StringComparison.OrdinalIgnoreCase ) )
			_bodyRenderer.Sequence.Time = 0f;
		_bodyRenderer.Sequence.Looping = loop;
		_bodyRenderer.Sequence.Blending = allowNativeBlend && !paused;
		_bodyRenderer.PlaybackRate = effectiveRate;
		_currentClip = resolved;
		_currentRate = rate;
		return true;
	}

	private void RefreshCurrentWeaponAttachment( bool force )
	{
		var weapon = GetActiveWeapon();
		bool weaponChanged = force || weapon != _lastActiveWeapon;
		_lastActiveWeapon = weapon;

		if ( weaponChanged && weapon.IsValid() )
		{
			if ( weapon is SithLightsaber saber && _coloredSabers.Add( saber ) && Mannequin.IsValid() )
				saber.BladeColor = Mannequin.DefaultSaberColor;

			if ( weapon is SithWeapon sithWeapon )
				sithWeapon.RefreshWorldModel();
			else
				AttachNonSithWeaponToRightHand( weapon );
		}
		else if ( weapon.IsValid() && weapon is not SithWeapon && weapon.WorldModel.IsValid() )
		{
			AttachNonSithWeaponToRightHand( weapon );
		}

		bool hideRightHand = weapon.IsValid() && weapon.WorldModel.IsValid() && weapon is not SithFists;
		if ( _bodyRenderer.IsValid() )
			_bodyRenderer.BodyGroups = hideRightHand ? 1UL : ulong.MaxValue;

		if ( !Controller.IsProxy && Mannequin.IsValid() )
			Mannequin.SyncedHideRightHand = hideRightHand;
	}

	private void AttachNonSithWeaponToRightHand( BaseCombatWeapon weapon )
	{
		if ( !_bodyRenderer.IsValid() || !weapon.IsValid() || !weapon.WorldModel.IsValid() )
			return;

		var rhand = _bodyRenderer.GetBoneObject( "k_rhand" );
		if ( !rhand.IsValid() || weapon.WorldModel.Parent == rhand )
			return;

		var rhandPivot = Mannequin?.ContentMount?.GetRightHandPivotOffset( Mannequin.Model3do ) ?? Vector3.Zero;
		weapon.WorldModel.SetParent( rhand, false );
		weapon.WorldModel.LocalPosition = rhandPivot + new Vector3( 0f, 0f, 3.5f );
		weapon.WorldModel.LocalRotation = Rotation.From( -90f, 0f, 0f );
	}

	private void RestoreNonSithWeaponWorldModel( BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() || !weapon.WorldModel.IsValid() || !_origRenderer.IsValid() )
			return;

		var holdBone = _origRenderer.GetBoneObject( weapon.HoldBone ) ?? weapon.GameObject;
		weapon.WorldModel.SetParent( holdBone, false );
		weapon.WorldModel.LocalPosition = Vector3.Zero;
		weapon.WorldModel.LocalRotation = Rotation.Identity;
	}

	private BaseCombatWeapon GetActiveWeapon()
	{
		if ( !Controller.IsValid() )
			return null;

		var inv = Controller.Components.Get<BaseInventoryComponent>( FindMode.EverythingInSelfAndDescendants );
		return inv?.ActiveItem as BaseCombatWeapon;
	}

	private static int GetBaseArmedMode( BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() )
			return 0;

		if ( weapon is SithLightsaber )
			return 2;

		if ( weapon is SithFists or SithThermalDetonator or SithSequencerCharge )
			return 0;

		return 1;
	}

	private void UpdateOwnerFootsteps()
	{
		var pos = Controller.WorldPosition;
		var delta = (pos - _lastStepPos).WithZ( 0f ).Length;
		_lastStepPos = pos;

		if ( !Controller.IsOnGround || Controller.IsSwimming || Controller.IsDucking )
		{
			_stepDistance = 0f;
			return;
		}

		float horizSpeed = Controller.Velocity.WithZ( 0f ).Length;
		if ( horizSpeed < 25f )
		{
			_stepDistance = 0f;
			return;
		}

		_stepDistance += delta;
		bool running = horizSpeed >= 245f;
		float stride = running ? 88f : 64f;
		if ( _stepDistance < stride )
			return;

		_stepDistance -= stride;
		_stepLeftNext = !_stepLeftNext;

		string side = _stepLeftNext ? "l" : "r";
		string gait = running ? "run" : "walk";
		string surface = GetGroundSurfaceCategory();

		if ( !PlaySoundEvent( $"{side}{gait}{surface}" ) )
			PlaySoundEvent( $"{side}{gait}hard" );
	}

	private void UpdateFallingAudio()
	{
		if ( Application.IsDedicatedServer )
			return;

		bool screaming = Controller.IsAirborne && Controller.Velocity.z < -480f;
		if ( !screaming )
		{
			if ( _fallingHandle is not null )
				SithMount.StopSoundHandle( ref _fallingHandle, 0.06f );
			return;
		}

		var url = FindSoundEventUrl( "falling" );
		if ( !string.IsNullOrWhiteSpace( url ) )
		{
			var file = SoundFile.Load( url );
			bool isLocal = !Controller.IsProxy;
			bool isFp = isLocal && !Controller.ThirdPerson;
			SithMount.MaintainLoopOnEntity( ref _fallingHandle, file, Controller.GameObject, 0.85f, isLocal, isFp, 200f, 1000f, Vector3.Up * 56f );
		}
	}

	private string GetGroundSurfaceCategory()
	{
		if ( Controller.GroundComponent is Component comp && comp.IsValid() )
		{
			var tags = comp.GameObject.Tags;
			if ( tags.Has( "water" ) )
				return "water";
			if ( tags.Has( "metal" ) || tags.Has( "grate" ) )
				return "metal";
			if ( tags.Has( "dirt" ) || tags.Has( "sand" ) || tags.Has( "grass" ) || tags.Has( "mud" ) )
				return "earth";
		}

		// Physics surface under the feet: JKDF2 levels carry their surface flags as metal / water / dirt
		// surfaces, and the same mapping covers ordinary s&box maps and props.
		for ( var surface = Controller.GroundSurface; surface.IsValid(); surface = surface.GetBaseSurface() )
		{
			string name = surface.ResourceName ?? string.Empty;
			if ( surface.AudioSurface == AudioSurface.Water || name.Contains( "water", StringComparison.OrdinalIgnoreCase ) )
				return "water";

			if ( surface.AudioSurface is AudioSurface.Metal or AudioSurface.Steel || name.Contains( "metal", StringComparison.OrdinalIgnoreCase ) )
				return "metal";

			if ( surface.AudioSurface is AudioSurface.Soil or AudioSurface.Sand or AudioSurface.Gravel or AudioSurface.Snow ||
				name.Contains( "dirt", StringComparison.OrdinalIgnoreCase ) || name.Contains( "grass", StringComparison.OrdinalIgnoreCase ) ||
				name.Contains( "sand", StringComparison.OrdinalIgnoreCase ) || name.Contains( "mud", StringComparison.OrdinalIgnoreCase ) )
				return "earth";

			if ( surface.GetBaseSurface() == surface )
				break;
		}

		return "hard";
	}

	private bool PlaySoundEvent( string eventName, bool broadcastToOthers = true )
	{
		if ( Application.IsDedicatedServer )
			return false;

		var url = FindSoundEventUrl( eventName );
		if ( string.IsNullOrWhiteSpace( url ) )
			return false;

		var entity = Controller.IsValid() ? Controller.GameObject : GameObject;
		bool isLocal = Controller.IsValid() && !Controller.IsProxy;
		bool isFp = isLocal && !Controller.ThirdPerson;
		SithMount.PlaySoundOnEntity( url, entity, 0.8f, isLocal, isFp, 160f, 800f, Vector3.Up * 32f );

		if ( broadcastToOthers && isLocal && Mannequin.IsValid() )
			Mannequin.BroadcastCharacterSound( eventName, 0.8f );

		return true;
	}

	internal void PlayRemoteSoundEvent( string eventName, float volume )
	{
		if ( Application.IsDedicatedServer || !Controller.IsValid() )
			return;

		var url = FindSoundEventUrl( eventName );
		if ( !string.IsNullOrWhiteSpace( url ) )
			SithMount.PlaySoundOnEntity( url, Controller.GameObject, volume, isLocalPlayer: false, isFirstPerson: false, 160f, 800f, Vector3.Up * 32f );
	}

	private string FindSoundEventUrl( string eventName )
	{
		if ( string.IsNullOrWhiteSpace( eventName ) || Mannequin?.ContentMount is not { } mount )
			return null;

		var entries = _soundClass?.GetAll( eventName );
		if ( entries is null || entries.Count == 0 )
			entries = _fallbackSoundClass?.GetAll( eventName );

		if ( entries is null || entries.Count == 0 )
			return null;

		var chosen = entries[Game.Random.Int( 0, entries.Count - 1 )];
		return mount.FindSoundUrl( chosen.WavFile );
	}

	private static float NormalizeAngle( float angle )
	{
		angle %= 360f;
		if ( angle > 180f ) angle -= 360f;
		if ( angle < -180f ) angle += 360f;
		return angle;
	}

	[ConCmd( "sith_unpossess" )]
	public static void UnpossessCommand()
	{
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() )
			return;

		foreach ( var ch in scene.GetAllComponents<SithCharacter>() )
		{
			if ( ch.IsValid() && ch.Controller.IsValid() && !ch.Controller.IsProxy )
			{
				ch.TriggerUnpossess();
				return;
			}
		}
	}
}
