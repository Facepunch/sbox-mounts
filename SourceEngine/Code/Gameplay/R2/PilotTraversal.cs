using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Sandbox.Animation;
using Sandbox.Movement;

namespace Source1.R2;

/// <summary>
/// Owns Pilot ledge-mantle detection, swept pull-up interpolation, high-ledge hang and jump cancel.
/// Optional first-person arms use pov_pete_core.mdl (falling back to pov_mlt_hero_jack.mdl) and degrade to
/// pure displacement when the model is unavailable.
/// </summary>
internal sealed class PilotMantleController
{
	const string PrimaryArmsModel = "models/weapons/arms/pov_pete_core.mdl";
	const string FallbackArmsModel = "models/weapons/arms/pov_mlt_hero_jack.mdl";
	const string ArmsProgressParameter = "progress";
	const string ArmsRoleParameter = "traversal_role";
	const float ProbeStepCount = 24f;

	static readonly (string Role, string Sequence)[] MantleRoleSequences =
	[
		("low", "ptpov_WallMantle_HighAbove"),
		("medium", "ptpov_WallMantle_Above"),
		("high", "ptpov_WallMantle_Level"),
		("tall", "ptpov_WallMantle_Below"),
		("low_crouch", "ptpov_WallMantle_HighAbove_Crouch"),
		("medium_crouch", "ptpov_WallMantle_Above_Crouch"),
		("high_crouch", "ptpov_WallMantle_Level_Crouch"),
		("tall_crouch", "ptpov_WallMantle_Below_Crouch"),
		("hang", "ptpov_Mantle_Idle")
	];

	internal bool IsActive { get; private set; }
	internal Vector3 WallNormal { get; private set; }
	internal bool IsLedgeHang { get; private set; }
	internal float Progress => IsActive && _duration > 0.01f ? Math.Clamp( _elapsed / _duration, 0f, 1f ) : 0f;
	internal string PoseRole => IsLedgeHang ? "hang" : _high ? (!_waitCompleted ? _grabRole : _pullRole) : _pullRole;
	internal float PoseProgress => IsLedgeHang
		? (_hangElapsed / PilotParkourRules.MantleHangLoopDuration) % 1f
		: !_high ? Progress
		: !_waitCompleted ? Math.Clamp( _elapsed / MathF.Max( _grabDuration, 0.001f ), 0f, 1f ) * PilotParkourRules.MantleGrabEnd
		: Math.Clamp( (_elapsed - _grabDuration) / MathF.Max( _duration - _grabDuration, 0.001f ), 0f, 1f );

	Vector3 _start;
	Vector3 _hang;
	Vector3 _end;
	bool _high;
	bool _waitCompleted;
	string _grabRole;
	string _pullRole;
	float _grabDuration;
	float _duration;
	float _elapsed;
	float _hangElapsed;
	TimeUntil _cooldownUntil;

	GameObject _arms;
	SkinnedModelRenderer _armsRenderer;
	Graph _armsGraph;
	readonly Dictionary<string, int> _armsRoleIndices = new( StringComparer.Ordinal );
	Task<Model> _armsLoad;
	bool _armsAttempted;

	internal void Reset()
	{
		HideArms();
		IsActive = IsLedgeHang = _high = _waitCompleted = false;
		WallNormal = Vector3.Zero;
		_start = _end = _hang = Vector3.Zero;
		_grabRole = _pullRole = null;
		_duration = 0f;
		_elapsed = _grabDuration = _hangElapsed = 0f;
	}

	internal bool TryStart( PilotMoveMode host )
	{
		if ( IsActive || _cooldownUntil > 0f || host.Slide.IsActive ) return false;
		var eyeForward = host.EyeForwardFlat();
		var pushingForward = host.WishDir.LengthSquared > 0.01f && Vector3.Dot( host.WishDir, eyeForward ) > 0.35f;
		if ( !pushingForward && !host.HasJumpBuffered ) return false;

		var halfWidth = host.BodyHalfWidth;
		var reach = halfWidth + 18f;
		var wallProbeOrigin = host.WorldPosition + Vector3.Up * 38f;
		var wallHit = host.TraceWallRay( wallProbeOrigin, wallProbeOrigin + eyeForward * reach );
		if ( !wallHit.Hit && !wallHit.StartedSolid )
		{
			wallProbeOrigin = host.WorldPosition + Vector3.Up * 22f;
			wallHit = host.TraceWallRay( wallProbeOrigin, wallProbeOrigin + eyeForward * reach );
		}
		if ( !wallHit.Hit || wallHit.StartedSolid || wallHit.Normal.z >= PilotParkourRules.WalkableNormalZ || PilotMoveMode.IsNoClimb( wallHit ) )
			return false;

		var wallNormalFlat = wallHit.Normal.WithZ( 0 );
		if ( wallNormalFlat.LengthSquared < 0.01f || Vector3.Dot( eyeForward, -wallNormalFlat.Normal ) < 0.55f )
			return false;

		// Probe downward onto the ledge top from above head height down to waist height (22-88u).
		var ledgePointXY = wallHit.HitPosition - wallNormalFlat.Normal * (halfWidth + 6f);
		var topStart = new Vector3( ledgePointXY.x, ledgePointXY.y, host.WorldPosition.z + 92f );
		var topEnd = new Vector3( ledgePointXY.x, ledgePointXY.y, host.WorldPosition.z + 22f );
		var ledgeHit = host.TraceWallRay( topStart, topEnd );
		if ( !ledgeHit.Hit || ledgeHit.StartedSolid || ledgeHit.Normal.z < PilotParkourRules.WalkableNormalZ || PilotMoveMode.IsNoClimb( ledgeHit ) )
			return false;

		var climbHeight = ledgeHit.HitPosition.z - host.WorldPosition.z;
		if ( climbHeight < 22f || climbHeight > 88f ) return false;

		var destPos = new Vector3( ledgePointXY.x, ledgePointXY.y, ledgeHit.HitPosition.z + 2f );
		var hullCheck = host.TracePilotHull( destPos, destPos );
		if ( hullCheck.StartedSolid || hullCheck.Hit ) return false;

		var start = host.WorldPosition;
		var high = PilotParkourRules.RequiresMantleHang( climbHeight );
		var hang = start.WithZ( MathF.Max( start.z, ledgeHit.HitPosition.z - PilotParkourRules.MantleHangReach ) );
		var grabDuration = high && hang.z > start.z ? PilotParkourRules.MantleGrabDuration : 0f;
		var pullDuration = PilotParkourRules.ComputeMantleDuration( climbHeight );
		var duration = grabDuration + pullDuration;
		var grabEnd = grabDuration / duration;
		var previous = start;
		for ( var i = 1; i <= ProbeStepCount; ++i )
		{
			var next = PilotParkourRules.SampleMantlePath( start, hang, destPos, i / ProbeStepCount, grabEnd );
			var trace = host.TracePilotHull( previous, next );
			if ( trace.StartedSolid || trace.Hit ) return false;
			previous = next;
		}

		host.Wallrun.End( host );
		host.Slide.End( host, playStopSound: false );
		IsActive = true;
		_start = start;
		_hang = hang;
		_high = high;
		_end = destPos;
		WallNormal = wallNormalFlat.Normal;
		var crouched = host.Controller.IsDucking;
		_grabRole = crouched ? "tall_crouch" : "tall";
		_pullRole = high ? (crouched ? "high_crouch" : "high") : SelectMantleRole( climbHeight, crouched );
		_duration = duration;
		_grabDuration = grabDuration;
		_elapsed = 0f;
		_hangElapsed = 0f;
		var immediatePull = _high && _grabDuration == 0f && PilotParkourRules.AcceptMantlePull( host.RawInput.x );
		IsLedgeHang = _high && _grabDuration == 0f && !immediatePull;
		_waitCompleted = immediatePull;
		WarmPresentation( host );
		host.OnMantleStarted();
		host.Controller.Body.Velocity = Vector3.Zero;
		host.Controller.PreventGrounding( _duration + 0.05f );
		if ( !_high ) host.Parkour?.PlayMovementSound( host.Settings.SoundMantleMedium, host.Settings.SoundMantle3P );
		else if ( immediatePull ) host.Parkour?.PlayMovementSound( host.Settings.SoundMantleLow, host.Settings.SoundMantle3P );
		else if ( !IsLedgeHang ) host.Parkour?.PlayMovementSound( "mantle_extralow", host.Settings.SoundMantle3P );
		else host.Parkour?.PlayMovementSound( "mantle_idle" );
		host.SyncParkourState();
		return true;
	}

	internal bool TryVaultCancel( PilotMoveMode host, float dt )
	{
		if ( !host.HasJumpBuffered || _duration <= 0f || (_high ? !IsLedgeHang : Progress < 0.25f) )
			return false;

		var settings = host.Settings;
		host.ConsumeJumpBuffer();
		var fromHang = IsLedgeHang;
		var dir = fromHang ? WallNormal : host.EyeForwardFlat();
		Reset();
		_cooldownUntil = settings.TraversalCooldown;
		host.ResetAirJumpAfterVault();
		host.ApplyPilotJump( dir * MathF.Max( settings.SprintSpeed, 280f )
			+ Vector3.Up * PilotParkourRules.JumpSpeedForHeight( settings.JumpHeight, settings.WorldGravity ), 0.15f, dt );
		host.Parkour?.NotifyJump( false );
		host.SyncParkourState();
		return true;
	}

	internal void Step( PilotMoveMode host, float dt )
	{
		if ( !IsActive ) return;
		var body = host.Controller.Body;
		var oldProgress = Progress;
		var holdPhase = _grabDuration / _duration;
		var stepDt = MathF.Max( dt, 0f );

		if ( IsLedgeHang )
		{
			_hangElapsed += stepDt;
			// Raw forward input is intentional: camera yaw may look up to 90 degrees sideways while holding.
			var ledge = host.TraceWallRay( _end + Vector3.Up * 5f, _end - Vector3.Up * 6f );
			if ( host.RawInput.x < -0.5f || !ledge.Hit || ledge.StartedSolid
				|| ledge.Normal.z < PilotParkourRules.WalkableNormalZ || PilotMoveMode.IsNoClimb( ledge )
				|| MathF.Abs( ledge.HitPosition.z - (_end.z - 2f) ) > 2f )
			{
				Abort( host );
				return;
			}
			if ( !PilotParkourRules.AcceptMantlePull( host.RawInput.x ) )
			{
				body.Velocity = Vector3.Zero;
				return;
			}
			IsLedgeHang = false;
			_waitCompleted = true;
			host.Parkour?.PlayMovementSound( host.Settings.SoundMantleLow, host.Settings.SoundMantle3P );
			host.Controller.PreventGrounding( _duration * (1f - holdPhase) + 0.05f );
		}

		var rawNextElapsed = _elapsed + stepDt;
		if ( _high && !_waitCompleted && rawNextElapsed >= _grabDuration
			&& PilotParkourRules.AcceptMantlePull( host.RawInput.x ) )
		{
			_waitCompleted = true;
			host.Parkour?.PlayMovementSound( host.Settings.SoundMantleLow, host.Settings.SoundMantle3P );
			host.Controller.PreventGrounding( MathF.Max( _duration - rawNextElapsed, 0f ) + 0.05f );
		}

		var cap = _high && !_waitCompleted ? holdPhase : 1f;
		var nextElapsed = MathF.Min( rawNextElapsed, _duration * cap );
		var progress = nextElapsed >= _duration * cap ? cap : nextElapsed / _duration;
		var steps = Math.Clamp( (int)MathF.Ceiling( (progress - oldProgress) * ProbeStepCount ), 1, (int)ProbeStepCount );
		var previous = host.WorldPosition;
		for ( var i = 1; i <= steps; ++i )
		{
			var sample = float.Lerp( oldProgress, progress, i / (float)steps );
			var next = PilotParkourRules.SampleMantlePath( _start, _hang, _end, sample, holdPhase );
			var trace = host.TracePilotHull( previous, next );
			if ( trace.StartedSolid || trace.Hit )
			{
				Abort( host );
				return;
			}
			body.WorldPosition = next;
			host.WorldPosition = next;
			previous = next;
		}
		_elapsed = nextElapsed;
		body.Velocity = Vector3.Zero;

		if ( _high && !_waitCompleted && progress >= holdPhase )
		{
			IsLedgeHang = true;
			host.Parkour?.PlayMovementSound( "mantle_idle" );
			return;
		}
		if ( progress < 1f ) return;

		if ( _high ) host.Parkour?.PlayMovementSound( host.Settings.SoundLandDefault );
		var forward = (_end - _start).WithZ( 0 );
		Reset();
		_cooldownUntil = host.Settings.TraversalCooldown;
		host.OnMantleCompleted();
		if ( forward.LengthSquared > 0.01f ) body.Velocity = forward.Normal * MathF.Min( host.Settings.SprintSpeed, 210f );
		host.SyncParkourState();
	}

	void Abort( PilotMoveMode host )
	{
		var away = WallNormal;
		Reset();
		_cooldownUntil = host.Settings.TraversalCooldown;
		host.Controller.PreventGrounding( 0.05f );
		if ( host.Controller.Body.IsValid() ) host.Controller.Body.Velocity = away * 36f;
		host.SyncParkourState();
	}

	// -- Optional first-person mantle arms ------------------------------------------------------------------------------

	static string SelectMantleRole( float climbHeight, bool crouched ) =>
		(climbHeight < 16f ? "low" : climbHeight < 45f ? "medium" : climbHeight < 78f ? "high" : "tall")
		+ (crouched ? "_crouch" : "");

	internal void WarmPresentation( PilotMoveMode host )
	{
		if ( Application.IsHeadless || Application.IsDedicatedServer || host.IsProxy || host.Scene is not { IsValid: true } ) return;
		TryFinalizeArmsLoad( host );
		if ( _armsAttempted || _armsLoad is not null || _arms.IsValid() ) return;
		_armsAttempted = true;
		_armsLoad = LoadArmsModelAsync();
	}

	static async Task<Model> LoadArmsModelAsync()
	{
		try
		{
			var model = await ModelLoader.LoadAsync( $"mount://r2/{PrimaryArmsModel}.vmdl" );
			if ( model is { IsError: false } && model.IsValid() ) return model;
			model = await ModelLoader.LoadAsync( $"mount://r2/{FallbackArmsModel}.vmdl" );
			return model is { IsError: false } && model.IsValid() ? model : null;
		}
		catch ( Exception e )
		{
			Log.Trace( $"R2 Pilot mantle arms unavailable: {e.Message}" );
			return null;
		}
	}

	void TryFinalizeArmsLoad( PilotMoveMode host )
	{
		if ( _armsLoad is not { IsCompleted: true } ) return;
		var task = _armsLoad;
		_armsLoad = null;
		if ( task.IsCompletedSuccessfully && task.Result is { IsError: false } model && model.IsValid() )
			CreateArms( host, model );
	}

	/// <summary>Updates first-person mantle arms transform and clip scrub from the render-frame camera.</summary>
	internal void UpdateArmsPresentation( PilotMoveMode host, CameraComponent camera, in CameraView view )
	{
		TryFinalizeArmsLoad( host );
		if ( !_arms.IsValid() || !_armsRenderer.IsValid() ) return;

		var visible = IsActive && !host.IsProxy && !host.Controller.ThirdPerson && host.Controller.UseCameraControls
			&& camera is { IsValid: true, Active: true } && !camera.RenderExcludeTags.Has( "firstperson" );
		if ( !visible )
		{
			HideArms();
			return;
		}

		var hasClip = SampleArmsClip();
		var progress = Progress;
		var position = hasClip
			? view.Position
			: view.Position + view.Rotation * new Vector3( 8f - 4f * progress, 0f, -10f + 4f * MathF.Sin( progress * MathF.PI ) );
		_arms.WorldTransform = new Transform( position, view.Rotation );
		if ( !_arms.Enabled ) _arms.Enabled = true;
		if ( !_armsRenderer.RenderOptions.Overlay ) _armsRenderer.RenderOptions.Overlay = true;
	}

	bool SampleArmsClip()
	{
		if ( _armsGraph is null || _armsRoleIndices.Count == 0 || !_armsRenderer.IsValid() || !_armsRenderer.Animation.IsValid )
			return false;
		var role = PoseRole;
		if ( role is null || !_armsRoleIndices.TryGetValue( role, out var index ) )
			index = 0;
		var parameters = _armsRenderer.Animation.Parameters;
		if ( _armsRoleIndices.Count > 1 ) parameters.TrySet( ArmsRoleParameter, (float)index );
		return parameters.TrySet( ArmsProgressParameter, Math.Clamp( PoseProgress, 0f, 1f ) );
	}

	void CreateArms( PilotMoveMode host, Model model )
	{
		DisposePresentation();
		_armsAttempted = true;
		if ( host.Scene is not { IsValid: true } ) return;

		_arms = new GameObject( host.Scene, false, "Pilot Mantle Arms" );
		_arms.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		_arms.Tags.Add( "firstperson" );
		_armsRenderer = _arms.AddComponent<SkinnedModelRenderer>();
		_armsRenderer.Model = model;
		_armsRenderer.RenderOptions.Game = false;
		_armsRenderer.RenderOptions.Overlay = false;
		_armsRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;

		TryBuildArmsGraph( model );
		_arms.Enabled = false;
	}

	void TryBuildArmsGraph( Model model )
	{
		try
		{
			var clips = ModelClips.Of( model );
			var skeleton = clips.Skeleton;
			if ( skeleton is null || clips.Count == 0 )
			{
				_armsRenderer.UseAnimGraph = false;
				return;
			}

			var loadedClips = new List<Clip>( MantleRoleSequences.Length );
			foreach ( var (role, seqName) in MantleRoleSequences )
			{
				if ( !clips.TryGetValue( seqName, out var clip ) || !clip.IsValid() ) continue;
				_armsRoleIndices[role] = loadedClips.Count;
				loadedClips.Add( clip );
			}

			if ( loadedClips.Count == 0 )
			{
				_armsRenderer.UseAnimGraph = false;
				return;
			}

			var builder = Graph.Builder.WithSkeleton( skeleton );
			var progress = builder.AddControlParameter( ArmsProgressParameter, GraphBuilder.NodeKind.Float, new() { DefaultFloat = 0, Min = 0, Max = 1 } );
			var roleParam = builder.AddControlParameter( ArmsRoleParameter, GraphBuilder.NodeKind.Float, new() { DefaultFloat = 0, Min = 0, Max = Math.Max( 1, loadedClips.Count - 1 ) } );
			var samples = new GraphBuilder.Node[loadedClips.Count];
			for ( var i = 0; i < loadedClips.Count; i++ )
				samples[i] = builder.TimeControlledClip( loadedClips[i], progress, new() { SampleRootMotion = false } );

			GraphBuilder.Node root;
			if ( samples.Length == 1 )
			{
				root = samples[0];
			}
			else
			{
				var blend = builder.BlendSpace( roleParam, looping: false );
				for ( var i = 0; i < samples.Length; i++ ) blend.Add( i, samples[i] );
				root = blend;
			}

			_armsGraph = builder.Create( root, "R2 Pilot Mantle Arms" );
			_armsRenderer.Animation.Graph = _armsGraph;
			_armsRenderer.UseAnimGraph = true;
		}
		catch ( Exception e )
		{
			Log.Trace( $"R2 Pilot mantle arms clip graph unavailable: {e.Message}" );
			_armsRoleIndices.Clear();
			_armsGraph?.Dispose();
			_armsGraph = null;
			if ( _armsRenderer.IsValid() ) _armsRenderer.UseAnimGraph = false;
		}
	}

	internal void HideArms()
	{
		if ( _armsRenderer.IsValid() && _armsRenderer.RenderOptions.Overlay ) _armsRenderer.RenderOptions.Overlay = false;
		if ( _arms.IsValid() && _arms.Enabled ) _arms.Enabled = false;
	}

	internal void DisposePresentation()
	{
		_armsLoad = null;
		_armsAttempted = false;
		_armsRoleIndices.Clear();
		if ( _armsRenderer.IsValid() )
		{
			_armsRenderer.Animation.Graph = null;
			_armsRenderer.UseAnimGraph = false;
		}
		if ( _arms.IsValid() ) _arms.Destroy();
		_armsRenderer = null;
		_arms = null;
		_armsGraph?.Dispose();
		_armsGraph = null;
	}
}

/// <summary>Zipline riding motor: host grants a session, owner sweeps along the rope at Settings.ZiplineSpeed.</summary>
public sealed partial class PilotMoveMode
{
	const float ZiplineReleaseRepelTime = 0.2f;

	PilotZipline _zipline;
	PilotZiplineRider _ziplineRider;
	int _ziplineSession = -1;
	float _ziplineFraction;
	int _ziplineDirection = 1;
	bool _ziplineAcquired;
	bool _ziplineActive;

	internal bool IsZiplining => _ziplineActive && _zipline.IsValid() && _zipline.IsUsable;

	internal bool StepZiplineMovement( float dt )
	{
		if ( IsProxy || !Controller.IsValid() || !Controller.Body.IsValid() ) return false;
		// A positional motor must divide by the same delta the physics world integrates.
		dt = MathF.Max( 0.0001f, Time.Delta );
		_ziplineRider = GetComponent<PilotZiplineRider>();
		if ( _ziplineRider is not { IsValid: true, Active: true } || !_ziplineRider.Line.IsValid()
			|| !_ziplineRider.Line.IsUsable || Parkour is not { Equipped: true }
			|| GetComponent<TitanPilot>() is { IsPilotFree: false } )
		{
			if ( _ziplineActive ) EndZipline( false );
			return false;
		}
		if ( _ziplineSession != _ziplineRider.Session )
		{
			if ( _ziplineActive ) EndZipline( false );
			_ziplineSession = _ziplineRider.Session;
			_zipline = _ziplineRider.Line;
			if ( !PilotZiplineRules.CanReach( Controller.EyeTransform.Position, _zipline.WorldStart, _zipline.WorldEnd ) )
			{
				_ziplineRider.Detach( _ziplineSession );
				_zipline = null;
				return false;
			}
			_ziplineFraction = PilotZiplineRules.ClosestFraction( Controller.EyeTransform.Position, _zipline.WorldStart, _zipline.WorldEnd );
			_ziplineDirection = PilotZiplineRules.ChooseDirection(
				_zipline.WorldStart, _zipline.WorldEnd, Controller.EyeTransform.Forward, _ziplineFraction );
			_ziplineAcquired = false;
			_ziplineActive = true;
			Wallrun.End( this );
			Mantle.Reset();
			Slide.End( this, playStopSound: false );
			_engineGroundJumpFired = false;
			_canCoyoteJump = false;
			_doubleJumpsRemaining = 1;
			Parkour?.StartZiplineSound();
		}
		if ( !_ziplineActive ) return false;
		if ( _jumpBuffered || _duckBuffered || DuckHeld() )
		{
			var jumped = _jumpBuffered;
			ConsumeJumpBuffer();
			_duckBuffered = false;
			EndZipline( jumped, MathF.Min( dt, MaxMotionSubstepSeconds ) );
			SyncParkourState();
			return true;
		}

		var start = _zipline.WorldStart;
		var end = _zipline.WorldEnd;
		if ( !PilotZiplineRules.IsValidSegment( start, end ) )
		{
			EndZipline( false );
			return false;
		}

		var hand = WorldPosition + Vector3.Up * PilotZiplineRules.HandHeight;
		if ( _ziplineAcquired )
			_ziplineFraction = PilotZiplineRules.ClosestFraction( hand, start, end );
		var nearest = start + (end - start) * PilotZiplineRules.ClosestFraction( hand, start, end );
		if ( hand.Distance( nearest ) > MathF.Max( 32f, _zipline.AutoDetachDistance ) )
		{
			EndZipline( false );
			return false;
		}
		if ( _ziplineAcquired && ((_ziplineDirection > 0 && _ziplineFraction >= 1f) || (_ziplineDirection < 0 && _ziplineFraction <= 0f)) )
		{
			EndZipline( false );
			return false;
		}

		var fraction = _ziplineAcquired
			? PilotZiplineRules.Advance( _ziplineFraction, _ziplineDirection, Settings.ZiplineSpeed, (end - start).Length, dt )
			: _ziplineFraction;
		var desired = PilotZiplineRules.RiderPosition( start, end, fraction );
		var offset = desired - WorldPosition;
		var maxStep = MathF.Max( 1f, Settings.ZiplineSpeed * dt );
		if ( offset.Length > maxStep ) desired = WorldPosition + offset.Normal * maxStep;

		var hit = TracePilotHull( WorldPosition, desired );
		if ( hit.StartedSolid || hit.Hit )
		{
			EndZipline( false );
			Controller.Body.Velocity = Vector3.Zero;
			return true;
		}

		_ziplineFraction = fraction;
		if ( !_ziplineAcquired && offset.Length <= maxStep ) _ziplineAcquired = true;
		Controller.Body.Velocity = (desired - WorldPosition) / dt;
		Controller.PreventGrounding( 0.1f );
		_ziplineRider.IsRiding = true;
		SyncParkourState();
		return true;
	}

	void EndZipline( bool jumped, float dt = 0f )
	{
		var wasActive = _ziplineActive;
		_ziplineActive = false;
		if ( _ziplineRider.IsValid() ) _ziplineRider.Detach( _ziplineSession );
		_zipline = null;
		if ( wasActive ) Parkour?.StopZiplineSound();
		if ( !Controller.IsValid() || !Controller.Body.IsValid() ) return;
		Controller.RestoreGrounding();
		_wallRepelUntil = ZiplineReleaseRepelTime;
		if ( jumped )
		{
			var velocity = Controller.Body.Velocity;
			ApplyPilotJump( velocity.WithZ( MathF.Max( velocity.z,
				PilotParkourRules.JumpSpeedForHeight( Settings.JumpHeight, Settings.WorldGravity ) ) ), 0.15f, dt );
			Parkour?.NotifyJump( false );
		}
		SyncParkourState();
	}

	internal void ResetZipline()
	{
		if ( _ziplineActive )
		{
			EndZipline( false );
		}
		else
		{
			if ( _ziplineRider.IsValid() ) _ziplineRider.Detach( _ziplineSession );
			_zipline = null;
			Parkour?.StopZiplineSound( playDetach: false );
		}
		_zipline = null;
		_ziplineRider = null;
		_ziplineSession = -1;
		_ziplineAcquired = false;
		_ziplineActive = false;
	}
}

/// <summary>
/// Placeable straight rope. Existing map ziplines bind both endpoints without teleporting the player;
/// E asks the host for a ride session and jump or duck leaves it.
/// </summary>
[Title( "Titanfall 2 Pilot Zipline" ), Category( "Titanfall 2" )]
public sealed class PilotZipline : Component, Component.IPressable
{
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Start { get; set; } = new( 0, 0, 96 );
	[Property, Sync( SyncFlags.FromHost )] public Vector3 End { get; set; } = new( 512, 0, 96 );
	[Property, Sync( SyncFlags.FromHost )] public GameObject StartAnchor { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public GameObject EndAnchor { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool DrawCable { get; set; } = true;
	[Property, Sync( SyncFlags.FromHost )] public float AutoDetachDistance { get; set; } = 150f;
	[Sync( SyncFlags.FromHost )] public bool UseWorldEndpoints { get; set; }
	[Property, Hide] public RespawnZipline MapSource { get; set; }

	internal bool IsUsable => Active && (MapSource is null || MapSource is { IsValid: true, Active: true });
	public Vector3 WorldStart => StartAnchor.IsValid() ? StartAnchor.WorldPosition
		: (UseWorldEndpoints || MapSource is not null) ? Start : WorldTransform.PointToWorld( Start );
	public Vector3 WorldEnd => EndAnchor.IsValid() ? EndAnchor.WorldPosition
		: (UseWorldEndpoints || MapSource is not null) ? End : WorldTransform.PointToWorld( End );

	GameObject _visual;
	GameObject _startVisual;
	GameObject _endVisual;
	GameObject _interaction;
	BoxCollider _useCollider;

	Component.IPressable.Tooltip? Component.IPressable.GetTooltip( Component.IPressable.Event e ) =>
		new( "Zipline", "cable", "E to ride; jump or duck to leave" );

	bool Component.IPressable.CanPress( Component.IPressable.Event e ) =>
		e.Source is PlayerController player && CanUse( player );

	bool CanUse( PlayerController player ) => IsUsable && player is { IsValid: true, Active: true }
		&& player.GameObject.GetComponent<PilotParkour>() is { Equipped: true }
		&& player.GetComponent<TitanPilot>() is not { IsPilotFree: false }
		&& !player.IsSwimming
		&& player.GetComponentInParent<ISitTarget>( false ) is null
		&& PilotZiplineRules.CanReach( player.EyeTransform.Position, WorldStart, WorldEnd );

	bool Component.IPressable.Press( Component.IPressable.Event e )
	{
		if ( e.Source is not PlayerController player || !CanUse( player ) ) return false;
		if ( Networking.IsActive && !Networking.IsHost )
		{
			RequestUse( player.GameObject );
			return true;
		}
		return TryUseOnHost( player );
	}

	[Rpc.Host]
	void RequestUse( GameObject target )
	{
		if ( !Networking.IsHost || !target.IsValid() ) return;
		var player = target.GetComponent<PlayerController>();
		if ( !player.IsValid() || (Rpc.Caller is not null && player.Network.Owner != Rpc.Caller) ) return;
		TryUseOnHost( player );
	}

	internal bool TryUseOnHost( PlayerController player )
	{
		if ( !Networking.IsHost || !CanUse( player ) ) return false;
		var start = WorldStart;
		var end = WorldEnd;
		var fraction = PilotZiplineRules.ClosestFraction( player.EyeTransform.Position, start, end );
		var point = start + (end - start) * fraction;
		var query = Scene.Trace.Ray( player.EyeTransform.Position, point )
			.IgnoreGameObjectHierarchy( player.GameObject )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile" );
		if ( MapSource.IsValid() ) query = query.IgnoreGameObjectHierarchy( MapSource.GameObject );
		if ( query.Run().Hit ) return false;
		var existingRider = player.GameObject.Components.Get<PilotZiplineRider>( FindMode.EverythingInSelf );
		var rider = existingRider ?? player.GameObject.AddComponent<PilotZiplineRider>();
		if ( existingRider is null && player.GameObject.Network is { Active: true } network )
			network.Refresh();
		return rider.AttachOnHost( this );
	}

	protected override void OnStart() => UpdateCable();
	protected override void OnUpdate() => UpdateCable();

	void UpdateCable()
	{
		var start = WorldStart;
		var end = WorldEnd;
		if ( !PilotZiplineRules.IsValidSegment( start, end ) )
		{
			DestroyCable();
			return;
		}
		if ( !_interaction.IsValid() )
		{
			_interaction = new GameObject( GameObject, true, "Zipline interaction" );
			_interaction.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_interaction.Tags.Add( "trigger" );
			_useCollider = _interaction.AddComponent<BoxCollider>();
			_useCollider.IsTrigger = true;
		}
		_interaction.WorldPosition = (start + end) * 0.5f;
		_interaction.WorldRotation = Rotation.LookAt( end - start );
		_useCollider.Scale = new Vector3( (end - start).Length, 12f, 12f );

		if ( !DrawCable || Application.IsHeadless || Application.IsDedicatedServer )
		{
			if ( _visual.IsValid() ) _visual.Destroy();
			_visual = null;
			_startVisual = null;
			_endVisual = null;
			return;
		}
		if ( !_visual.IsValid() )
		{
			_visual = new GameObject( GameObject, true, "Zipline cable" );
			_visual.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_startVisual = new GameObject( _visual, true, "Start" );
			_endVisual = new GameObject( _visual, true, "End" );
			var line = _visual.AddComponent<LineRenderer>();
			line.Points = [_startVisual, _endVisual];
			line.Width = new Curve( new Curve.Frame( 0f, 1.25f ), new Curve.Frame( 1f, 1.25f ) );
			line.Color = new Gradient( new Gradient.ColorFrame( 0, new Color( .25f, .25f, .25f ) ), new Gradient.ColorFrame( 1, new Color( .25f, .25f, .25f ) ) );
			line.Additive = false;
			line.CastShadows = false;
		}
		_startVisual.WorldPosition = start;
		_endVisual.WorldPosition = end;
	}

	void DestroyCable()
	{
		if ( _visual.IsValid() ) _visual.Destroy();
		if ( _interaction.IsValid() ) _interaction.Destroy();
		_visual = null;
		_interaction = null;
		_startVisual = null;
		_endVisual = null;
		_useCollider = null;
	}

	protected override void OnDisabled() => DestroyCable();
	protected override void OnDestroy() => DestroyCable();
}

/// <summary>Host grants a particular rope session; owning movement can end only that session.</summary>
[Title( "Titanfall 2 Zipline Rider" ), Category( "Titanfall 2" )]
public sealed class PilotZiplineRider : Component
{
	[Sync( SyncFlags.FromHost )] public PilotZipline Line { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Session { get; private set; }
	[Sync] public bool IsRiding { get; internal set; }

	TimeUntil _reattachDelay;

	internal bool AttachOnHost( PilotZipline line )
	{
		if ( !Networking.IsHost || Line.IsValid() || _reattachDelay > 0f ) return false;
		Line = line;
		Session++;
		Enabled = true;
		return true;
	}

	internal void Detach( int session )
	{
		if ( session != Session ) return;
		if ( !IsProxy ) IsRiding = false;
		if ( Networking.IsHost ) EndOnHost( session );
		else RequestEnd( session );
	}

	[Rpc.Host]
	void RequestEnd( int session )
	{
		if ( !Networking.IsHost || (Rpc.Caller is not null && Network.Owner != Rpc.Caller) ) return;
		EndOnHost( session );
	}

	void EndOnHost( int session )
	{
		if ( session != Session ) return;
		Line = null;
		_reattachDelay = .35f;
	}

	protected override void OnUpdate()
	{
		var player = GetComponent<PlayerController>();
		var parkour = GetComponent<PilotParkour>();
		if ( player is not { IsValid: true, Active: true } || parkour is not { Equipped: true, Active: true }
			|| player.GetComponent<TitanPilot>() is { IsPilotFree: false }
			|| !Line.IsValid() || !Line.IsUsable )
		{
			if ( Networking.IsHost && Line.IsValid() ) EndOnHost( Session );
			if ( !IsProxy ) IsRiding = false;
		}
	}

	protected override void OnDisabled()
	{
		if ( Line.IsValid() ) Detach( Session );
	}
}

/// <summary>
/// Periodically bridges Respawn map ziplines to networked PilotZipline interaction.
/// Static map ropes are not networked objects, so the host spawns a lightweight networked
/// PilotZipline proxy with UseWorldEndpoints=true so clients share the component and RPCs/sync work.
/// </summary>
public sealed class PilotZiplineMapBridge : GameObjectSystem<PilotZiplineMapBridge>
{
	readonly Dictionary<RespawnZipline, PilotZipline> _bridged = [];
	TimeUntil _nextDiscovery;

	public PilotZiplineMapBridge( Scene scene ) : base( scene ) =>
		Listen( Stage.StartFixedUpdate, 5, Discover, nameof( Discover ) );

	void Discover()
	{
		if ( !Networking.IsHost || !Scene.IsValid() || _nextDiscovery > 0f ) return;
		_nextDiscovery = 1f;
		PruneDestroyedBridges();

		foreach ( var rope in Scene.GetAllComponents<RespawnZipline>() )
		{
			if ( rope is not { IsValid: true, Active: true } ) continue;
			if ( _bridged.TryGetValue( rope, out var existing ) && existing.IsValid() )
			{
				if ( Networking.IsActive && existing.GameObject != rope.GameObject && !existing.GameObject.Network.Active )
					existing.GameObject.NetworkSpawn();
				continue;
			}
			if ( rope.GameObject.GetComponent<PilotZipline>() is { IsValid: true } direct )
			{
				_bridged[rope] = direct;
				continue;
			}
			if ( !PilotZiplineRules.IsValidSegment( rope.Start, rope.End ) ) continue;

			PilotZipline zipline;
			if ( rope.GameObject.Network is { Active: true } ropeNet )
			{
				zipline = rope.GameObject.AddComponent<PilotZipline>();
				ConfigureBridge( zipline, rope );
				ropeNet.Refresh();
			}
			else
			{
				var go = new GameObject( Scene, false, $"Zipline Bridge ({rope.GameObject.Name})" )
				{
					WorldPosition = rope.Start,
					NetworkMode = NetworkMode.Object
				};
				go.Flags |= GameObjectFlags.NotSaved;
				zipline = go.AddComponent<PilotZipline>();
				ConfigureBridge( zipline, rope );
				go.Enabled = true;
				if ( Networking.IsActive ) go.NetworkSpawn();
			}
			_bridged[rope] = zipline;
		}
	}

	static void ConfigureBridge( PilotZipline zipline, RespawnZipline rope )
	{
		zipline.Start = rope.Start;
		zipline.End = rope.End;
		zipline.UseWorldEndpoints = true;
		zipline.AutoDetachDistance = rope.AutoDetachDistance;
		zipline.MapSource = rope;
		zipline.DrawCable = false;
	}

	void PruneDestroyedBridges()
	{
		if ( _bridged.Count == 0 ) return;
		List<RespawnZipline> stale = null;
		foreach ( var (rope, zipline) in _bridged )
		{
			if ( rope.IsValid() && zipline.IsValid() ) continue;
			stale ??= [];
			stale.Add( rope );
			if ( !rope.IsValid() && zipline.IsValid() && zipline.GameObject.IsValid()
				&& zipline.GameObject.GetComponent<RespawnZipline>() is null )
				zipline.GameObject.Destroy();
		}
		if ( stale is null ) return;
		foreach ( var rope in stale ) _bridged.Remove( rope );
	}
}
