using System;

namespace Source1.R5;

/// <summary>
/// Optional 1:1 Apex Legends movement controller layered cleanly onto <see cref="PlayerController"/>.
/// Disabled by default (<see cref="MovementEnabled"/> = false; toggleable in the Apex Menu or via <c>apex_movement 1</c>).
/// When enabled: authentic downhill momentum sliding &amp; slide-jumping, animated wall-climbing with rhythmic camera/hand
/// cadence, edge ledge-hanging &amp; peeking, smooth animated ledge mantling, Octane Jump Pad double-jump, Pathfinder
/// grapple swing, and Valkyrie VTOL hover jets.
/// </summary>
[Title( "Apex Legends Movement" ), Category( "Source 1" )]
public sealed class ApexPlayerMovement : Component
{
	[ConVar( "apex_movement", Help = "Enable Apex Legends sliding, wall-climbing, ledge hanging, and mantling (disabled by default)." )]
	public static bool MovementEnabled { get; set; } = false;

	private PlayerController _player;

	// Movement states
	public bool IsSliding { get; private set; }
	public bool IsClimbing { get; private set; }
	public bool IsHangingLedge { get; private set; }
	public bool IsMantling { get; private set; }
	public bool HasActiveClimbState => IsClimbing || IsHangingLedge || IsMantling;
	public Vector3 WallNormal => _wallNormal;
	public float MantleHeightDelta { get; private set; }
	public float SlideSpeed { get; private set; }
	public float CurrentSpeed => _player.IsValid() ? _player.Velocity.WithZ( 0 ).Length : 0f;

	/// <summary>First-person viewmodel offset driven by climbing, ledge-hanging, and mantling animations.</summary>
	public Vector3 ClimbViewOffset { get; private set; }

	// Slide state
	private Vector3 _slideDir;
	private TimeSince _sinceSlideBoost = 10f;
	private float _climbHeightUsed;
	private bool _wasGrounded = true;
	private bool _hasDoubleJump;
	private bool _jumpReleasedSinceLaunch;

	// Wall climb, ledge hang & animated mantle state
	private float _climbPhase;
	private int _lastClimbStep = -1;
	private Vector3 _wallNormal;
	private Vector3 _ledgeTopPos;
	private Vector3 _ledgeHangPos;
	private TimeSince _hangAge;
	private Vector3 _mantleStart;
	private Vector3 _mantleEnd;
	private float _mantleElapsed;
	private const float MantleDuration = 0.42f;
	private const float MaxHangDuration = 3.2f;
	private TimeSince _sinceClimbExit = 10f;
	private bool _savedGravity = true;
	private bool _savedMotion = true;
	private bool _savedInput = true;
	private bool _holdingKinematic;

	// Dedicated 1st-person climb / ledge-hang / mantle arms rig using each Legend's native pov_pilot_* sequences
	private GameObject _climbArmsObj;
	private SkinnedModelRenderer _climbArmsRenderer;
	private MountedModel _climbArmsMounted;
	private AnimationPlayer _climbArmsAnim;
	private Model _climbArmsModel;
	private string _climbArmsPath;
	private string _climbArmsMatGroup = "default";
	private string _fpClimbClip;
	private string _fpHangClip;
	private string _fpMantleBelowClip;
	private string _fpMantleLevelClip;
	private string _fpMantleAboveClip;
	private string _fpMantleHighClip;
	private string _fpActiveState;
	private bool _weaponsHiddenForClimb;
	private readonly List<(ModelRenderer Renderer, bool GameOpt, bool OverlayOpt)> _hiddenWeaponRenderers = [];

	// Temporary speed modifiers (Octane Stim, Bangalore Double Time, Bloodhound Ult, Arc Star slow)
	private float _speedBuffMult = 1f;
	private TimeUntil _speedBuffUntil;
	private float _stunSlowMult = 1f;
	private TimeUntil _stunSlowUntil;

	// Active Pathfinder Grapple anchor
	private bool _grappling;
	private Vector3 _grapplePoint;
	private TimeSince _grappleAge;

	// Active Valkyrie VTOL Jets fuel (0..1)
	public float VtolFuel { get; private set; } = 1f;
	public bool IsUsingVtol { get; private set; }

	protected override void OnStart()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		_wasGrounded = _player.IsValid() && _player.IsOnGround;
	}

	protected override void OnDisabled()
	{
		ReleaseKinematic();
		RestoreHiddenWeaponViewModels();
		SetClimbArmsVisible( false );
	}

	protected override void OnDestroy()
	{
		ReleaseKinematic();
		RestoreHiddenWeaponViewModels();
		_climbArmsAnim?.Dispose();
		_climbArmsAnim = null;
		if ( _climbArmsObj.IsValid() )
			_climbArmsObj.Destroy();
	}

	public void ApplySpeedBuff( float multiplier, float duration )
	{
		_speedBuffMult = MathF.Max( _speedBuffMult, multiplier );
		_speedBuffUntil = MathF.Max( (float)_speedBuffUntil, duration );
	}

	public void ApplyStunSlow( float duration, float slowMult = 0.50f )
	{
		_stunSlowMult = MathF.Min( _stunSlowMult, slowMult );
		_stunSlowUntil = MathF.Max( (float)_stunSlowUntil, duration );
	}

	public void GrantDoubleJump()
	{
		_hasDoubleJump = true;
		_jumpReleasedSinceLaunch = false;
	}

	public void StartGrapple( Vector3 anchor )
	{
		_grappling = true;
		_grapplePoint = anchor;
		_grappleAge = 0;
		CancelClimbMantle();
		IsSliding = false;
	}

	public void StopGrapple() => _grappling = false;

	private void TakeKinematic()
	{
		if ( _holdingKinematic || !_player.IsValid() ) return;
		_holdingKinematic = true;
		_savedInput = _player.UseInputControls;
		_player.UseInputControls = false;
		if ( _player.Body.IsValid() )
		{
			_savedGravity = _player.Body.Gravity;
			_savedMotion = _player.Body.MotionEnabled;
			_player.Body.Gravity = false;
			_player.Body.MotionEnabled = false;
			_player.Body.Velocity = Vector3.Zero;
		}
	}

	private void ReleaseKinematic()
	{
		if ( !_holdingKinematic ) return;
		_holdingKinematic = false;
		if ( !_player.IsValid() ) return;
		_player.UseInputControls = _savedInput;
		if ( _player.Body.IsValid() )
		{
			_player.Body.Gravity = _savedGravity;
			_player.Body.MotionEnabled = _savedMotion;
		}
	}

	private void CancelClimbMantle()
	{
		ReleaseKinematic();
		IsClimbing = false;
		IsHangingLedge = false;
		IsMantling = false;
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || _player.IsProxy )
			return;

		var dt = MathF.Min( Time.Delta, 0.05f );
		if ( dt <= 0f ) return;

		// Smoothly update animated 1st-person climb / ledge-hang / mantle viewmodel offsets every frame.
		Vector3 targetView = Vector3.Zero;
		if ( IsMantling )
		{
			_mantleElapsed += dt;
			var t = Math.Clamp( _mantleElapsed / MantleDuration, 0f, 1f );
			// Smooth two-phase mantle arc: pull up sharply first (hands vaulting), then push forward onto the roof!
			var upT = 1f - MathF.Pow( 1f - t, 3f );
			var fwdT = t * t * (3f - 2f * t);
			var pos = new Vector3(
				MathX.Lerp( _mantleStart.x, _mantleEnd.x, fwdT ),
				MathX.Lerp( _mantleStart.y, _mantleEnd.y, fwdT ),
				MathX.Lerp( _mantleStart.z, _mantleEnd.z, upT ) );
			_player.WorldPosition = pos;
			_player.GroundObject = null;
			_player.PreventGrounding( 0.1f );

			// Lower weapon during mantle vault, then smoothly raise it back up as feet touch the roof.
			var vaultDip = MathF.Sin( t * MathF.PI );
			targetView = new Vector3( -3.5f * vaultDip, 0f, -9.5f * vaultDip );

			if ( t >= 1f )
			{
				ReleaseKinematic();
				IsMantling = false;
				_sinceClimbExit = 0;
				_climbHeightUsed = 999f;
				if ( _player.Body.IsValid() )
				{
					var fwd = (-_wallNormal).WithZ( 0 );
					if ( fwd.LengthSquared > 0.01f )
						_player.Body.Velocity = fwd.Normal * 135f;
				}
				ApexMilesPlayer.Play( "player_zipline_detach", GameObject, world: false, volume: 0.35f, pitch: 1.25f );
			}
		}
		else if ( IsHangingLedge )
		{
			// Hands gripping the ledge edge, peeking cleanly over the lip!
			var breathe = MathF.Sin( Time.Now * 3.2f ) * 0.35f;
			_player.WorldPosition = _ledgeHangPos + Vector3.Up * breathe;
			_player.GroundObject = null;
			_player.PreventGrounding( 0.15f );
			targetView = new Vector3( -3.2f, 0f, -8.5f + breathe * 0.4f );

			// Press Forward (W) or Jump (Space) to mantle up over the ledge; Back (S) or Duck (Ctrl) to drop off!
			var wantMantle = Input.AnalogMove.x > 0.35f || Input.Pressed( "jump" );
			var wantDrop = Input.AnalogMove.x < -0.35f || Input.Pressed( "duck" ) || _hangAge > MaxHangDuration;
			if ( wantMantle )
			{
				BeginMantle();
			}
			else if ( wantDrop )
			{
				ReleaseKinematic();
				IsHangingLedge = false;
				_sinceClimbExit = 0;
				if ( _player.Body.IsValid() )
					_player.Body.Velocity = _wallNormal * 85f + Vector3.Down * 40f;
			}
		}
		else if ( IsClimbing )
		{
			// Rhythmic hand-over-hand climbing cadence (lower weapon & alternate left/right climb steps!)
			_climbPhase += dt * 11.5f;
			var side = MathF.Sin( _climbPhase ) * 1.4f;
			var vert = MathF.Abs( MathF.Cos( _climbPhase ) ) * 1.8f;
			targetView = new Vector3( -4.2f, side, -9.8f + vert );

			var stepIdx = (int)MathF.Floor( _climbPhase / MathF.PI );
			if ( stepIdx != _lastClimbStep )
			{
				_lastClimbStep = stepIdx;
				_player.PlayFootstepSound( _player.WorldPosition + Vector3.Up * 36f, 0.55f, stepIdx & 1 );
			}
		}

		ClimbViewOffset = Vector3.Lerp( ClimbViewOffset, targetView, Math.Clamp( dt * 14f, 0f, 1f ) );

		// Drive dedicated 1st-person Legend climb/hang/mantle hands using native pov_pilot_* sequences!
		UpdateFirstPersonClimbHands();
	}

	protected override void OnPreRender()
	{
		if ( !_player.IsValid() || _player.IsProxy )
			return;

		var showHands = HasActiveClimbState && !_player.ThirdPerson && Scene.Camera.IsValid();
		if ( !showHands )
		{
			if ( _weaponsHiddenForClimb )
				RestoreHiddenWeaponViewModels();
			SetClimbArmsVisible( false );
			return;
		}

		HideActiveWeaponViewModels();
		if ( !_climbArmsObj.IsValid() || !_climbArmsRenderer.IsValid() )
			return;

		var cam = Scene.Camera;
		_climbArmsObj.WorldPosition = cam.WorldPosition;
		_climbArmsObj.WorldRotation = cam.WorldRotation;

		// Match Apex's native 70 deg 1st-person viewmodel lens so climbing hands stay proportional at any FOV/aspect.
		var rect = cam.ScreenRect;
		var aspect = rect.Height > 0 ? rect.Width / rect.Height : Screen.Aspect;
		var tangent = MathF.Tan( cam.FieldOfView.DegreeToRadian() * 0.5f );
		if ( cam.FovAxis == CameraComponent.Axis.Horizontal ) tangent /= MathF.Max( aspect, 0.1f );
		var lens = MathF.Tan( (70f * 0.5f).DegreeToRadian() ) * 0.75f;
		var stretch = Math.Clamp( tangent / MathF.Max( lens, 0.01f ), 0.5f, 2.5f );
		_climbArmsObj.WorldScale = new Vector3( 1f, stretch, stretch );
		SetClimbArmsVisible( _climbArmsAnim is { IsReady: true } );
	}

	private void EnsureClimbArms()
	{
		var def = Components.Get<ApexLegendController>()?.Def
			?? ApexLegendCatalog.Get( ApexLegendController.LocalActiveLegend );
		var wantPath = def.ArmsModelPath;
		var wantMatGroup = string.IsNullOrEmpty( def.DefaultMaterialGroup ) ? "default" : def.DefaultMaterialGroup;
		if ( string.IsNullOrWhiteSpace( wantPath ) )
			return;

		if ( !_climbArmsObj.IsValid() || !_climbArmsRenderer.IsValid() || !_climbArmsMounted.IsValid() )
		{
			_climbArmsObj = new GameObject( GameObject, true, "apex_fp_climb_arms" );
			_climbArmsObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_climbArmsObj.NetworkMode = NetworkMode.Never;

			_climbArmsRenderer = _climbArmsObj.AddComponent<SkinnedModelRenderer>();
			_climbArmsRenderer.UseAnimGraph = false;
			_climbArmsRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			_climbArmsRenderer.RenderOptions.Game = false;
			_climbArmsRenderer.RenderOptions.Overlay = true;

			_climbArmsMounted = _climbArmsObj.AddComponent<MountedModel>();
			_climbArmsMounted.MountName = "r5";
			_climbArmsMounted.Renderer = _climbArmsRenderer;
			_climbArmsMounted.ModelPath = wantPath;
			_climbArmsPath = wantPath;
			_climbArmsMatGroup = wantMatGroup;
			_climbArmsModel = null;
			SetClimbArmsVisible( false );
		}
		else if ( !string.Equals( _climbArmsPath, wantPath, StringComparison.OrdinalIgnoreCase ) )
		{
			_climbArmsPath = wantPath;
			_climbArmsMatGroup = wantMatGroup;
			_climbArmsModel = null;
			_climbArmsMounted.ChangeModel( wantPath, keepVisible: false );
		}
		else
		{
			_climbArmsMatGroup = wantMatGroup;
		}

		if ( !_climbArmsRenderer.IsValid() || _climbArmsRenderer.Model is not { IsValid: true, IsError: false } mdl )
			return;

		var resolvedGroup = ApexLegendBody.ResolveMaterialGroup( mdl, _climbArmsMatGroup );
		if ( _climbArmsRenderer.MaterialGroup != resolvedGroup )
		{
			_climbArmsRenderer.MaterialGroup = resolvedGroup;
			if ( _climbArmsRenderer.SceneObject.IsValid() && !string.IsNullOrEmpty( resolvedGroup ) )
				_climbArmsRenderer.SceneObject.SetMaterialGroup( resolvedGroup );
		}

		if ( _climbArmsModel != mdl )
		{
			var seqs = ModelSequences.Of( mdl );
			_fpClimbClip = seqs.Get( "wall_climb" )?.Name
				?? seqs.Get( "ptpov_wall_climb" )?.Name
				?? seqs.All.FirstOrDefault( s => s.Name.Contains( "wall_climb", StringComparison.OrdinalIgnoreCase ) )?.Name;
			_fpHangClip = seqs.Get( "mantle_idle" )?.Name
				?? seqs.FindActivity( "ACT_VM_MANTLE_IDLE" );
			_fpMantleBelowClip = seqs.Get( "mantle_below" )?.Name
				?? seqs.FindActivity( "ACT_VM_MANTLE_BELOW" );
			_fpMantleLevelClip = seqs.Get( "mantle_level" )?.Name
				?? seqs.FindActivity( "ACT_VM_MANTLE_LEVEL" )
				?? _fpMantleBelowClip;
			_fpMantleAboveClip = seqs.Get( "mantle_above" )?.Name
				?? seqs.FindActivity( "ACT_VM_MANTLE_ABOVE" )
				?? _fpMantleLevelClip;
			_fpMantleHighClip = seqs.Get( "mantle_high" )?.Name
				?? seqs.FindActivity( "ACT_VM_MANTLE_HIGH" )
				?? _fpMantleAboveClip;

			var choices = new List<(string Name, bool Loop)>();
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			void Add( string clip, bool loop )
			{
				if ( !string.IsNullOrEmpty( clip ) && seen.Add( clip ) )
					choices.Add( (clip, loop) );
			}
			Add( _fpClimbClip, true );
			Add( _fpHangClip, true );
			Add( _fpMantleBelowClip, false );
			Add( _fpMantleLevelClip, false );
			Add( _fpMantleAboveClip, false );
			Add( _fpMantleHighClip, false );

			if ( choices.Count == 0 )
				return;

			_climbArmsAnim?.Dispose();
			_climbArmsAnim = new AnimationPlayer();
			if ( _climbArmsAnim.Ensure( _climbArmsRenderer, choices, _fpClimbClip ?? choices[0].Name ) )
				_climbArmsModel = mdl;
		}
	}

	private void UpdateFirstPersonClimbHands()
	{
		// Pre-warm the Legend's 1P climb arms model as soon as Apex Movement is enabled so the very first climb has zero pop-in.
		if ( MovementEnabled && !_player.ThirdPerson && _climbArmsModel is null )
			EnsureClimbArms();

		if ( !HasActiveClimbState || _player.ThirdPerson )
		{
			_fpActiveState = null;
			if ( _weaponsHiddenForClimb )
				RestoreHiddenWeaponViewModels();
			SetClimbArmsVisible( false );
			return;
		}

		EnsureClimbArms();
		if ( _climbArmsAnim is not { IsReady: true } )
			return;

		// Reset scale before sampling bone animation; OnPreRender re-applies viewmodel lens stretch.
		if ( _climbArmsObj.IsValid() )
			_climbArmsObj.WorldScale = Vector3.One;

		string desiredState;
		string clip;
		float rate = 1f;
		if ( IsMantling )
		{
			desiredState = "mantle";
			clip = MantleHeightDelta > 44f ? (_fpMantleHighClip ?? _fpMantleAboveClip ?? _fpMantleLevelClip)
				: MantleHeightDelta > 20f ? (_fpMantleAboveClip ?? _fpMantleLevelClip)
				: MantleHeightDelta < -6f ? (_fpMantleBelowClip ?? _fpMantleLevelClip)
				: (_fpMantleLevelClip ?? _fpMantleAboveClip);
			rate = 1.15f;
		}
		else if ( IsHangingLedge )
		{
			desiredState = "hang";
			clip = _fpHangClip ?? _fpClimbClip;
		}
		else
		{
			desiredState = "climb";
			clip = _fpClimbClip ?? _fpHangClip;
			rate = 1.1f;
		}

		if ( !string.IsNullOrEmpty( clip ) )
		{
			var restart = desiredState != _fpActiveState;
			_climbArmsAnim.Play( clip, rate: rate, restart: restart );
			_fpActiveState = desiredState;
		}
		_climbArmsAnim.Tick();
	}

	private void SetClimbArmsVisible( bool visible )
	{
		if ( !_climbArmsRenderer.IsValid() ) return;
		_climbArmsRenderer.Enabled = visible;
		if ( _climbArmsRenderer.SceneObject.IsValid() )
			_climbArmsRenderer.SceneObject.RenderingEnabled = visible;
	}

	private void HideActiveWeaponViewModels()
	{
		if ( _weaponsHiddenForClimb || !_player.IsValid() )
			return;
		_hiddenWeaponRenderers.Clear();
		foreach ( var vm in _player.GameObject.Root.Components.GetAll<BaseWeaponModel>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( !vm.IsValid() ) continue;
			foreach ( var mr in vm.GameObject.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
			{
				if ( !mr.IsValid() || (_climbArmsObj.IsValid() && mr.GameObject == _climbArmsObj) )
					continue;
				if ( mr.RenderOptions.Overlay || mr.RenderOptions.Game )
				{
					_hiddenWeaponRenderers.Add( (mr, mr.RenderOptions.Game, mr.RenderOptions.Overlay) );
					mr.RenderOptions.Game = false;
					mr.RenderOptions.Overlay = false;
				}
			}
		}
		_weaponsHiddenForClimb = true;
	}

	private void RestoreHiddenWeaponViewModels()
	{
		if ( !_weaponsHiddenForClimb )
			return;
		foreach ( var (mr, gameOpt, overlayOpt) in _hiddenWeaponRenderers )
		{
			if ( !mr.IsValid() ) continue;
			mr.RenderOptions.Game = gameOpt;
			mr.RenderOptions.Overlay = overlayOpt;
		}
		_hiddenWeaponRenderers.Clear();
		_weaponsHiddenForClimb = false;
	}

	private void BeginMantle()
	{
		IsClimbing = false;
		IsHangingLedge = false;
		IsMantling = true;
		_mantleStart = _player.WorldPosition;
		_mantleEnd = _ledgeTopPos;
		MantleHeightDelta = _ledgeTopPos.z - _mantleStart.z;
		_mantleElapsed = 0f;
		TakeKinematic();
		_player.PlayFootstepSound( _ledgeTopPos, 0.7f, 0 );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_player.IsValid() || _player.IsProxy || !_player.Body.IsValid() )
			return;

		// Disabled by default! When off, leave standard s&box movement completely untouched.
		if ( !MovementEnabled )
		{
			if ( IsSliding || IsClimbing || IsHangingLedge || IsMantling )
			{
				IsSliding = false;
				CancelClimbMantle();
			}
			return;
		}

		// Never interfere while the player is riding an Apex zipline or zip rail.
		if ( ApexZiplineNetwork.IsPlayerRiding( _player ) )
		{
			IsSliding = false;
			CancelClimbMantle();
			_wasGrounded = false;
			return;
		}

		// Kinematic ledge-hang & mantle are driven smoothly per render frame in OnUpdate().
		if ( IsHangingLedge || IsMantling )
			return;

		var dt = Time.Delta;
		if ( dt <= 0f ) return;

		if ( _speedBuffUntil <= 0f ) _speedBuffMult = 1f;
		if ( _stunSlowUntil <= 0f ) _stunSlowMult = 1f;

		var legend = Components.Get<ApexLegendController>()?.ActiveLegend;
		var grounded = _player.IsOnGround;
		var body = _player.Body;
		var vel = body.Velocity;
		var horiz = vel.WithZ( 0 );
		var speed = horiz.Length;

		if ( grounded )
		{
			_climbHeightUsed = 0f;
			IsClimbing = false;
			if ( !_wasGrounded )
			{
				_hasDoubleJump = false;
				IsUsingVtol = false;
			}
		}

		// 1. Pathfinder Grapple physics pull
		if ( _grappling )
		{
			var toAnchor = _grapplePoint - (_player.WorldPosition + Vector3.Up * 36f);
			var dist = toAnchor.Length;
			if ( dist < 56f || _grappleAge > 3.2f || Input.Pressed( "duck" ) )
			{
				_grappling = false;
			}
			else
			{
				var dir = toAnchor / MathF.Max( 1f, dist );
				var lookSteer = _player.EyeTransform.Forward * 0.25f;
				var pullDir = (dir + lookSteer).Normal;
				body.Velocity = Vector3.Lerp( vel, pullDir * 780f + Vector3.Up * 85f, Math.Clamp( dt * 6.5f, 0f, 1f ) );
				if ( Input.Pressed( "jump" ) && _grappleAge > 0.2f )
				{
					body.Velocity = pullDir * 720f + Vector3.Up * 340f;
					_grappling = false;
				}
				_wasGrounded = grounded;
				return;
			}
		}

		// 2. Determine Legend passive & active weapon speed bonuses
		var weapon = _player.Components.GetAll<ApexFirearm>( FindMode.EverythingInSelfAndDescendants )
			.FirstOrDefault( w => w.IsValid() && w.IsActive );
		var isHolsteredOrMelee = weapon is null;
		var passiveMult = 1f;
		if ( legend == ApexLegendId.MadMaggie && weapon is { AmmoTheme: ApexAmmoTheme.Shotgun } )
			passiveMult = 1.15f;
		else if ( legend == ApexLegendId.Revenant && _player.IsDucking && !IsSliding )
			passiveMult = 1.38f;
		else if ( isHolsteredOrMelee && Input.Down( "run" ) )
			passiveMult = 1.14f;

		var totalSpeedMult = _speedBuffMult * _stunSlowMult * passiveMult;

		// 3. Authentic 1:1 Apex Slide & Downhill Momentum
		var ducking = _player.IsDucking || Input.Down( "duck" );
		if ( !IsSliding )
		{
			if ( grounded && ducking && speed > 210f && _stunSlowMult > 0.8f )
			{
				IsSliding = true;
				_slideDir = horiz.Normal;
				var burstSpeed = _sinceSlideBoost >= 2.0f ? MathF.Max( speed + 145f, 445f ) * totalSpeedMult : MathF.Max( speed, 290f );
				if ( _sinceSlideBoost >= 2.0f ) _sinceSlideBoost = 0;
				SlideSpeed = Math.Clamp( burstSpeed, 220f, 640f );
				body.Velocity = _slideDir * SlideSpeed + Vector3.Up * vel.z;
				weapon?.TrySlideReloadShell();
			}
		}
		else
		{
			if ( !ducking || !grounded )
			{
				if ( Input.Down( "jump" ) || vel.z > 140f )
				{
					var jumpDir = (_slideDir * 0.85f + _player.EyeTransform.Forward.WithZ( 0 ).Normal * 0.15f).Normal;
					var launchSpeed = Math.Clamp( SlideSpeed + 75f, 340f, 560f );
					body.Velocity = jumpDir * launchSpeed + Vector3.Up * MathF.Max( vel.z, 315f );
				}
				IsSliding = false;
			}
			else
			{
				var groundTrace = Scene.Trace.Ray( _player.WorldPosition + Vector3.Up * 12f, _player.WorldPosition - Vector3.Up * 36f )
					.IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger" ).Run();
				var groundNormal = groundTrace.Hit ? groundTrace.Normal : Vector3.Up;
				var downhill = Vector3.Dot( _slideDir, groundNormal );

				var wishFwd = _player.EyeTransform.Forward.WithZ( 0 ).Normal;
				if ( wishFwd.LengthSquared > 0.01f )
					_slideDir = Vector3.Lerp( _slideDir, wishFwd, Math.Clamp( dt * 2.2f, 0f, 1f ) ).Normal;

				if ( downhill > 0.05f )
					SlideSpeed = MathF.Min( 640f, SlideSpeed + downhill * 560f * dt );
				else
					SlideSpeed = MathF.Max( 0f, SlideSpeed - (downhill < -0.04f ? 420f : 235f) * dt );

				if ( SlideSpeed < 150f )
					IsSliding = false;
				else
				{
					var slopeVel = _slideDir * SlideSpeed;
					body.Velocity = new Vector3( slopeVel.x, slopeVel.y, MathF.Min( vel.z, -24f ) );
				}
			}
		}

		// 4. Sprint / Buff horizontal speed boost when not sliding
		if ( !IsSliding && grounded && speed > 40f && MathF.Abs( totalSpeedMult - 1f ) > 0.02f )
		{
			var targetCap = (Input.Down( "run" ) ? 275f : 195f) * totalSpeedMult;
			if ( totalSpeedMult > 1f && speed < targetCap )
			{
				var boosted = horiz.Normal * MathF.Min( targetCap, speed + 420f * dt );
				body.Velocity = new Vector3( boosted.x, boosted.y, vel.z );
			}
			else if ( totalSpeedMult < 1f && speed > targetCap )
			{
				var slowed = horiz.Normal * targetCap;
				body.Velocity = new Vector3( slowed.x, slowed.y, vel.z );
			}
		}

		// 5. Octane Jump Pad Mid-Air Double Jump
		if ( !grounded && _hasDoubleJump )
		{
			if ( !Input.Down( "jump" ) )
				_jumpReleasedSinceLaunch = true;
			else if ( _jumpReleasedSinceLaunch && Input.Pressed( "jump" ) )
			{
				_hasDoubleJump = false;
				var dir = _player.EyeTransform.Forward.WithZ( 0 ).Normal;
				var wishSpeed = MathF.Max( speed, 420f );
				body.Velocity = dir * wishSpeed + Vector3.Up * 380f;
				ApexMilesPlayer.Play( "JumpPad_LaunchPlayer_1p", GameObject, world: false, volume: 0.7f );
				ApexEffects.SpawnImpact( Scene, _player.WorldPosition, Vector3.Up, ApexAmmoTheme.Energy );
			}
		}

		// 6. Valkyrie VTOL Jets Passive
		if ( legend == ApexLegendId.Valkyrie )
		{
			if ( !grounded && Input.Down( "jump" ) && VtolFuel > 0.03f && vel.z < 220f && !IsClimbing )
			{
				IsUsingVtol = true;
				VtolFuel = MathF.Max( 0f, VtolFuel - dt * 0.24f );
				var fwd = _player.EyeTransform.Forward.WithZ( 0 ).Normal;
				var targetZ = MathF.Min( 240f, vel.z + 920f * dt );
				var jetHoriz = Vector3.Lerp( horiz, fwd * 330f, Math.Clamp( dt * 4f, 0f, 1f ) );
				body.Velocity = new Vector3( jetHoriz.x, jetHoriz.y, targetZ );
			}
			else
			{
				IsUsingVtol = false;
				if ( grounded )
					VtolFuel = MathF.Min( 1f, VtolFuel + dt * 0.35f );
			}
		}
		else
		{
			IsUsingVtol = false;
		}

		// 7. Authentic Apex Wall-Climb, Ledge-Hang / Peek, & Animated Mantle!
		var maxClimbHeight = legend == ApexLegendId.Revenant ? 340f : 138f;
		var wantsClimb = !grounded && !IsUsingVtol && _sinceClimbExit > 0.25f && (Input.Down( "jump" ) || (IsClimbing && Input.AnalogMove.x > 0.2f));
		if ( wantsClimb && _climbHeightUsed < maxClimbHeight )
		{
			var fwd = _player.EyeTransform.Forward.WithZ( 0 );
			if ( fwd.LengthSquared > 0.01f ) fwd = fwd.Normal;
			else fwd = Vector3.Forward;

			var head = _player.WorldPosition + Vector3.Up * 66f;
			var chest = _player.WorldPosition + Vector3.Up * 42f;
			var waist = _player.WorldPosition + Vector3.Up * 18f;

			var wallHead = Scene.Trace.Ray( head, head + fwd * 34f ).IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger", "npc", "ragdoll" ).Run();
			var wallChest = Scene.Trace.Ray( chest, chest + fwd * 34f ).IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger", "npc", "ragdoll" ).Run();
			var wallWaist = Scene.Trace.Ray( waist, waist + fwd * 34f ).IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger", "npc", "ragdoll" ).Run();

			// Ledge detected when head/chest clears the wall while lower body still faces a solid wall!
			if ( !wallHead.Hit && (wallChest.Hit || wallWaist.Hit) )
			{
				var hitWall = wallChest.Hit ? wallChest : wallWaist;
				if ( MathF.Abs( hitWall.Normal.z ) < 0.35f )
				{
					var intoWall = (-hitWall.Normal).WithZ( 0 ).Normal;
					var topProbeStart = hitWall.HitPosition + intoWall * 24f + Vector3.Up * 56f;
					var topProbe = Scene.Trace.Ray( topProbeStart, topProbeStart - Vector3.Up * 72f )
						.IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger", "npc", "ragdoll" ).Run();
					if ( topProbe.Hit && topProbe.Normal.z > 0.65f )
					{
						// Check there is headroom on top of the ledge to stand cleanly.
						var standCheck = Scene.Trace.Ray( topProbe.HitPosition + Vector3.Up * 6f, topProbe.HitPosition + Vector3.Up * 72f )
							.IgnoreGameObjectHierarchy( _player.GameObject ).WithoutTags( "trigger", "npc", "ragdoll" ).Run();
						if ( !standCheck.Hit )
						{
							_wallNormal = hitWall.Normal;
							_ledgeTopPos = topProbe.HitPosition + Vector3.Up * 2f;
							_ledgeHangPos = hitWall.HitPosition + hitWall.Normal * 20f;
							_ledgeHangPos.z = topProbe.HitPosition.z - 54f;

							// Holding Forward (W) vaults straight up in one fluid mantle; releasing W hangs & peeks on the edge!
							if ( Input.AnalogMove.x > 0.45f )
							{
								BeginMantle();
							}
							else
							{
								IsClimbing = false;
								IsHangingLedge = true;
								_hangAge = 0;
								TakeKinematic();
								_player.PlayFootstepSound( hitWall.HitPosition, 0.65f, 1 );
							}
							_wasGrounded = grounded;
							return;
						}
					}
				}
			}

			if ( wallChest.Hit && MathF.Abs( wallChest.Normal.z ) < 0.35f )
			{
				if ( !IsClimbing )
				{
					_climbPhase = 0f;
					_lastClimbStep = -1;
				}
				IsClimbing = true;
				_wallNormal = wallChest.Normal;
				var climbSpeed = legend == ApexLegendId.Revenant ? 245f : 205f;
				// Smoothly slow near the top of the player's climb stamina just like Apex!
				var staminaFrac = 1f - (_climbHeightUsed / maxClimbHeight);
				var curSpeed = climbSpeed * Math.Clamp( 0.45f + staminaFrac * 0.75f, 0.35f, 1f );
				_climbHeightUsed += curSpeed * dt;
				body.Velocity = new Vector3( fwd.x * 35f, fwd.y * 35f, curSpeed );
			}
			else
			{
				IsClimbing = false;
			}
		}
		else
		{
			IsClimbing = false;
		}

		_wasGrounded = grounded;
	}
}
