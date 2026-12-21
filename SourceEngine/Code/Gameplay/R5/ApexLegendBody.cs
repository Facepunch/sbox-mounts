using System;

namespace Source1.R5;

public enum ApexLegend3PMode
{
	ApexWeaponsOnly = 0,
	AlwaysOn = 1,
	Off = 2
}

/// <summary>
/// Replaces s&amp;box's default Citizen third-person player model with the player's currently selected
/// Apex Legends character model, driven by Apex 3P <c>ACT_MP_*</c> animations (idle, walk, run, backward,
/// sprint, crouch, slide, jump/air/land, aim pitch/yaw, firing gesture, and reload overlay) with automatic
/// <c>ja_c_propGun</c> bone-merging for held Apex weapons.
/// In first person, renders <c>ShadowsOnly</c> for a grounded Legend shadow with zero camera clipping.
/// </summary>
[Title( "Apex 3P Legend Body" ), Category( "Source 1" )]
public sealed class ApexLegendBody : Component
{
	/// <summary>Controls when the 3rd-person Legend model replaces the default player model (configurable in the Apex Menu).</summary>
	public static ApexLegend3PMode BodyMode { get; set; } = ApexLegend3PMode.ApexWeaponsOnly;
	private PlayerController _player;
	private GameObject _bodyObj;
	private SkinnedModelRenderer _renderer;
	private MountedModel _mounted;
	private AnimationPlayer _anim;

	private string _desiredModelPath;
	private string _desiredMaterialGroup = "default";
	private Model _builtModel;
	private string _builtWeaponKey;
	private Model _pendingModel;
	private string _pendingWeaponKey;
	private List<(string Name, bool Loop)> _pendingChoices;
	private string _pendingIdle;

	// Resolved weapon-aware 3P clips for the current Legend model + equipped weapon
	private string _idleClip;
	private string _adsIdleClip;
	private string _walkFwdClip;
	private string _walkBackClip;
	private string _runFwdClip;
	private string _runBackClip;
	private string _sprintClip;
	private string _crouchIdleClip;
	private string _crouchFwdClip;
	private string _crouchBackClip;
	private string _slideClip;
	private string _jumpStartClip;
	private string _jumpStartBackClip;
	private string _jumpFloatClip;
	private string _jumpFloatBackClip;
	private string _jumpLandLowClip;
	private string _jumpLandMedClip;
	private string _jumpLandHighClip;
	private string _jumpLandClip;
	private string _wallClimbClip;
	private string _mantleIdleClip;
	private string _mantleBelowClip;
	private string _mantleLevelClip;
	private string _mantleAboveClip;
	private string _mantleHighClip;
	private string _fireGestureClip;
	private string _meleeGestureClip;
	private string _reloadOverlayClip;

	// Animation runtime state
	private float _bodyYaw;
	private float _stationaryGoalYaw = 720f;
	private float _lastEyeYaw;
	private float _smoothedYawRate;
	private float _sprintTiltFrac;
	private float _sprintTiltVel;
	private float _smoothMoveYaw;
	private float _smoothMoveYawBack;
	private float _crouchFrac;
	private bool _wasGrounded = true;
	private bool _wasMantling;
	private float _airFallSpeed;
	private float _jumpStartTimer;
	private bool _jumpStartRestart;
	private bool _jumpWasBackward;
	private float _landTimer;
	private string _activeLandClip;
	private bool _landRestart;
	private float _lastShotStamp = -1f;
	private bool _wasReloading;
	private bool _citizenHidden;

	// Track last bone-merged weapon renderer so we cleanly detach on weapon switch/drop
	private SkinnedModelRenderer _mergedWeaponRenderer;
	private BaseCombatWeapon _lastActiveWeapon;

	public SkinnedModelRenderer LegendRenderer => _renderer;

	internal static string ResolveMaterialGroup( Model model, string requested )
	{
		if ( model is null || !model.IsValid || model.MaterialGroupCount <= 0 )
			return "";
		if ( string.IsNullOrEmpty( requested ) || requested.Equals( "default", StringComparison.OrdinalIgnoreCase ) )
			return model.GetMaterialGroupName( 0 ) ?? "";
		return model.GetMaterialGroupIndex( requested ) >= 0
			? requested
			: (model.GetMaterialGroupName( 0 ) ?? "");
	}

	protected override void OnStart()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		if ( _player.IsValid() )
		{
			_bodyYaw = _player.EyeAngles.yaw;
			_lastEyeYaw = _bodyYaw;
		}
		EnsureBodyObject();
		var initialDef = Components.Get<ApexLegendController>()?.Def
			?? ApexLegendCatalog.Get( ApexLegendController.LocalActiveLegend );
		SetLegendModel( initialDef.ModelPath );
		ApplyMaterialGroup( initialDef.DefaultMaterialGroup );
	}

	protected override void OnDisabled()
	{
		RestoreCitizenVisibility();
		ClearMergedWeapon();
	}

	protected override void OnDestroy()
	{
		RestoreCitizenVisibility();
		ClearMergedWeapon();
		_anim?.Dispose();
		_anim = null;
		if ( _bodyObj.IsValid() )
			_bodyObj.Destroy();
	}

	/// <summary>Switches the 3rd-person Legend model immediately when the player selects a new Legend.</summary>
	public void SetLegendModel( string modelPath )
	{
		if ( string.IsNullOrWhiteSpace( modelPath ) ) return;
		if ( string.Equals( _desiredModelPath, modelPath, StringComparison.OrdinalIgnoreCase ) && _bodyObj.IsValid() )
			return;
		_desiredModelPath = modelPath;
		EnsureBodyObject();
		if ( _mounted.IsValid() )
		{
			_mounted.Enabled = true;
			if ( !string.Equals( _mounted.ModelPath, modelPath, StringComparison.OrdinalIgnoreCase ) || !_renderer.Model.IsValid() )
				_mounted.ChangeModel( modelPath, keepVisible: true );
		}
		_builtModel = null;
		_builtWeaponKey = null;
		_pendingModel = null;
		_pendingWeaponKey = null;
	}

	/// <summary>Applies a material group (e.g. Shadow Royale or Dummy color variant) onto the 3P Legend body.</summary>
	public void ApplyMaterialGroup( string materialGroup )
	{
		_desiredMaterialGroup = string.IsNullOrEmpty( materialGroup ) ? "default" : materialGroup;
		if ( _renderer.IsValid() && _renderer.Model is { IsValid: true, IsError: false } mdl )
		{
			var resolved = ResolveMaterialGroup( mdl, _desiredMaterialGroup );
			_renderer.MaterialGroup = resolved;
			if ( _renderer.SceneObject.IsValid() && !string.IsNullOrEmpty( resolved ) )
				_renderer.SceneObject.SetMaterialGroup( resolved );
		}
	}

	private void EnsureBodyObject()
	{
		if ( _bodyObj.IsValid() && _renderer.IsValid() && _mounted.IsValid() )
			return;

		_bodyObj = new GameObject( GameObject, true, "apex_legend_body" );
		_bodyObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_bodyObj.LocalPosition = Vector3.Zero;
		_bodyObj.LocalRotation = Rotation.Identity;

		_renderer = _bodyObj.AddComponent<SkinnedModelRenderer>();
		_renderer.UseAnimGraph = false;
		_renderer.CreateBoneObjects = true;
		_renderer.CreateAttachments = true;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.ShadowsOnly;

		_mounted = _bodyObj.AddComponent<MountedModel>();
		_mounted.MountName = "r5";
		_mounted.Renderer = _renderer;
		if ( !string.IsNullOrEmpty( _desiredModelPath ) )
			_mounted.ModelPath = _desiredModelPath;
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() )
		{
			_player = Components.GetInAncestorsOrSelf<PlayerController>();
			if ( !_player.IsValid() ) return;
		}

		var activeWeapon = FindActiveWeapon();
		var holdingApex = activeWeapon is ApexFirearm or ApexMeleeWeapon or ApexOrdnance;
		var shouldOverride = BodyMode == ApexLegend3PMode.AlwaysOn
			|| (BodyMode == ApexLegend3PMode.ApexWeaponsOnly && holdingApex);

		if ( !shouldOverride )
		{
			RestoreCitizenVisibility();
			ClearMergedWeapon();
			if ( _renderer.IsValid() )
			{
				_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				if ( _renderer.SceneObject.IsValid() )
					_renderer.SceneObject.RenderingEnabled = false;
			}
			return;
		}

		// Keep Legend model & material group synchronized with ApexLegendController.
		var desiredDef = Components.Get<ApexLegendController>()?.Def
			?? ApexLegendCatalog.Get( ApexLegendController.LocalActiveLegend );
		if ( !string.Equals( _desiredModelPath, desiredDef.ModelPath, StringComparison.OrdinalIgnoreCase ) )
			SetLegendModel( desiredDef.ModelPath );
		if ( !string.Equals( _desiredMaterialGroup, desiredDef.DefaultMaterialGroup, StringComparison.OrdinalIgnoreCase ) )
			ApplyMaterialGroup( desiredDef.DefaultMaterialGroup );

		EnsureBodyObject();

		if ( !_renderer.IsValid() || !_renderer.Model.IsValid() || _renderer.Model.IsError )
			return;

		var resolvedMatGroup = ResolveMaterialGroup( _renderer.Model, _desiredMaterialGroup );
		if ( _renderer.MaterialGroup != resolvedMatGroup )
		{
			_renderer.MaterialGroup = resolvedMatGroup;
			if ( _renderer.SceneObject.IsValid() && !string.IsNullOrEmpty( resolvedMatGroup ) )
				_renderer.SceneObject.SetMaterialGroup( resolvedMatGroup );
		}

		if ( _renderer.SceneObject.IsValid() )
			_renderer.SceneObject.RenderingEnabled = true;

		// Hide default s&box Citizen body + clothing once our Legend model is loaded
		HideCitizenBody();

		// 1P = ShadowsOnly (authentic Legend ground shadow, zero camera clip); 3P & remote proxies = fully visible
		var showBody = _player.ThirdPerson || _player.IsProxy;
		_renderer.RenderType = showBody
			? ModelRenderer.ShadowRenderType.On
			: ModelRenderer.ShadowRenderType.ShadowsOnly;
		_renderer.Tint = Color.White;

		var weaponKey = BuildWeaponAnimKey( activeWeapon );

		// Rebuild AnimationPlayer graph when Legend model swaps or weapon hold class changes
		if ( _builtModel != _renderer.Model || !string.Equals( _builtWeaponKey, weaponKey, StringComparison.OrdinalIgnoreCase ) )
			RebuildAnimationGraph( _renderer.Model, activeWeapon, weaponKey );

		UpdateBodyTransformAndAnimation( activeWeapon );
		SyncWeaponAttachment( activeWeapon, showBody );
	}

	protected override void OnPreRender()
	{
		// Keep default Citizen hidden even if clothing/equipment refreshes mid-frame
		if ( _citizenHidden )
			HideCitizenBody();

		// Keep bone-merged Apex 3P weapon locked identically to the Legend's world transform after WeaponWorldModel.OnUpdate
		if ( _renderer.IsValid() && _mergedWeaponRenderer.IsValid() && _mergedWeaponRenderer.BoneMergeTarget == _renderer )
			_mergedWeaponRenderer.WorldTransform = _renderer.WorldTransform;
	}

	private void HideCitizenBody()
	{
		if ( !_player.IsValid() || !_player.Renderer.IsValid() ) return;
		var bodyRoot = _player.Renderer.GameObject;
		if ( !bodyRoot.IsValid() ) return;

		foreach ( var mr in bodyRoot.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( !mr.IsValid() ) continue;
			if ( _bodyObj.IsValid() && (mr.GameObject == _bodyObj || mr.GameObject.IsDescendant( _bodyObj )) )
				continue;
			// Only hide the Citizen body and Citizen clothing bone-merged onto it (never hide held weapons or tools).
			var isCitizenOrClothing = mr == _player.Renderer
				|| (mr is SkinnedModelRenderer smr && smr.BoneMergeTarget == _player.Renderer);
			if ( !isCitizenOrClothing )
				continue;
			if ( mr.SceneObject.IsValid() )
				mr.SceneObject.RenderingEnabled = false;
		}
		_citizenHidden = true;
	}

	private void RestoreCitizenVisibility()
	{
		if ( !_citizenHidden || !_player.IsValid() || !_player.Renderer.IsValid() ) return;
		var bodyRoot = _player.Renderer.GameObject;
		if ( !bodyRoot.IsValid() ) return;

		foreach ( var mr in bodyRoot.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( mr.IsValid() && mr.SceneObject.IsValid() )
				mr.SceneObject.RenderingEnabled = true;
		}
		_citizenHidden = false;
	}

	private BaseCombatWeapon FindActiveWeapon()
	{
		if ( !_player.IsValid() ) return null;
		foreach ( var w in _player.Components.GetAll<BaseCombatWeapon>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( w.IsValid() && w.IsActive )
				return w;
		}
		return null;
	}

	private static string BuildWeaponAnimKey( BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() ) return "unarmed";
		if ( weapon is ApexFirearm f && !string.IsNullOrEmpty( f.ScriptName ) )
			return f.ScriptName;
		if ( weapon is ApexMeleeWeapon )
			return "melee";
		if ( weapon is ApexOrdnance )
			return "grenade";
		return weapon.HoldType ?? "rifle";
	}

	private static List<string> BuildActivityModifiers( BaseCombatWeapon weapon )
	{
		var mods = new List<string>( 4 );
		if ( !weapon.IsValid() )
		{
			mods.Add( "unarmed" );
			return mods;
		}

		if ( weapon is ApexFirearm f && !string.IsNullOrEmpty( f.ScriptName ) )
			mods.Add( f.ScriptName );

		var hold = weapon.HoldType?.ToLowerInvariant() ?? "";
		if ( hold == "pistol" || weapon is ApexFirearm { ScriptName: "mp_weapon_wingman" or "mp_weapon_semipistol" or "mp_weapon_autopistol" or "mp_weapon_shotgun_pistol" } )
			mods.Add( "pistol" );
		else if ( hold == "shotgun" )
			mods.Add( "shotgun" );
		else if ( hold == "melee" || weapon is ApexMeleeWeapon )
			mods.Add( "melee" );
		else if ( hold == "grenade" || weapon is ApexOrdnance )
			mods.Add( "grenade" );
		else
			mods.Add( "rifle" );

		return mods;
	}

	private void RebuildAnimationGraph( Model model, BaseCombatWeapon weapon, string weaponKey )
	{
		// If we are already prefetching/building this exact (model, weaponKey) pair, continue calling Ensure() without resetting!
		if ( _anim is not null && _pendingModel == model && string.Equals( _pendingWeaponKey, weaponKey, StringComparison.OrdinalIgnoreCase ) && _pendingChoices is not null )
		{
			if ( _anim.Ensure( _renderer, _pendingChoices, _pendingIdle ) )
			{
				_builtModel = model;
				_builtWeaponKey = weaponKey;
			}
			return;
		}

		var seqs = ModelSequences.Of( model );
		if ( seqs is null ) return;

		var mods = BuildActivityModifiers( weapon );
		var adsMods = mods.Append( "ads" ).ToArray();
		var fwdMods = mods.Append( "movingforward" ).ToArray();
		var backMods = mods.Append( "movingbackward" ).ToArray();

		static bool IsExoticModifier( string m ) => m is "dualwield" or "akimbo" or "whip" or "dualkatana"
			or "broad_sword" or "hook_sword" or "artifact_dagger" or "broadsword" or "rivnationbat"
			or "breachbeamwhip" or "beamsaber" or "katana" or "shield" or "carrying";

		string Pick( string activity, IReadOnlyCollection<string> active = null, bool delta = false )
		{
			var want = active ?? mods;
			string best = null;
			var bestScore = int.MinValue;
			foreach ( var s in seqs.All )
			{
				if ( !string.Equals( s.Activity, activity, StringComparison.OrdinalIgnoreCase ) )
					continue;
				if ( delta && !s.Delta )
					continue;
				if ( !delta && s.Delta )
					continue;

				var score = 0;
				var seqMods = s.ActivityModifiers ?? [];
				foreach ( var sm in seqMods )
				{
					if ( want.Contains( sm, StringComparer.OrdinalIgnoreCase ) )
						score += 20;
					else if ( IsExoticModifier( sm.ToLowerInvariant() ) )
						score -= 120;
					else if ( sm.Equals( "movingbackward", StringComparison.OrdinalIgnoreCase )
						|| sm.Equals( "sprinting", StringComparison.OrdinalIgnoreCase )
						|| sm.Equals( "ads", StringComparison.OrdinalIgnoreCase ) )
						score -= 35;
					else
						score -= 8;
				}
				if ( s.Name.Contains( "akimbo", StringComparison.OrdinalIgnoreCase )
					|| s.Name.Contains( "breachbeam", StringComparison.OrdinalIgnoreCase )
					|| s.Name.Contains( "hooksword", StringComparison.OrdinalIgnoreCase )
					|| s.Name.Contains( "broadsword", StringComparison.OrdinalIgnoreCase )
					|| s.Name.Contains( "dualkatana", StringComparison.OrdinalIgnoreCase )
					|| s.Name.Contains( "artifact", StringComparison.OrdinalIgnoreCase ) )
					score -= 100;

				if ( score > bestScore )
				{
					bestScore = score;
					best = s.Name;
				}
			}
			return best ?? seqs.FindActivity( activity, want, delta ) ?? seqs.FindActivity( activity, Array.Empty<string>(), delta );
		}

		var fallbackIdle = Pick( "ACT_MP_STAND_IDLE" )
			?? Pick( "ACT_IDLE" )
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )?.Name
			?? seqs.All.FirstOrDefault()?.Name;

		_idleClip = fallbackIdle;
		_adsIdleClip = Pick( "ACT_MP_STAND_IDLE", adsMods ) ?? _idleClip;
		_walkFwdClip = Pick( "ACT_MP_WALK_FORWARD" ) ?? Pick( "ACT_WALK" ) ?? _idleClip;
		_walkBackClip = Pick( "ACT_MP_WALK_BACKWARD" ) ?? _walkFwdClip;
		_runFwdClip = Pick( "ACT_MP_RUN_FORWARD" ) ?? Pick( "ACT_RUN" ) ?? _walkFwdClip;
		_runBackClip = Pick( "ACT_MP_RUN_BACKWARD" ) ?? _runFwdClip;
		_sprintClip = Pick( "ACT_MP_SPRINT" ) ?? _runFwdClip;
		_crouchIdleClip = Pick( "ACT_MP_CROUCH_IDLE" ) ?? _idleClip;
		_crouchFwdClip = Pick( "ACT_MP_CROUCHWALK_FORWARD" ) ?? _crouchIdleClip;
		_crouchBackClip = Pick( "ACT_MP_CROUCHWALK_BACKWARD" ) ?? _crouchFwdClip;
		_slideClip = Pick( "ACT_MP_CROUCHSLIDE" ) ?? Pick( "ACT_MP_SLIDE" ) ?? _crouchFwdClip;
		_jumpStartClip = Pick( "ACT_MP_JUMP_START", fwdMods ) ?? Pick( "ACT_MP_JUMP_START" ) ?? Pick( "ACT_MP_JUMP" );
		_jumpStartBackClip = Pick( "ACT_MP_JUMP_START", backMods ) ?? _jumpStartClip;
		_jumpFloatClip = Pick( "ACT_MP_JUMP_FLOAT", fwdMods ) ?? Pick( "ACT_MP_JUMP_FLOAT" ) ?? Pick( "ACT_MP_AIRWALK" ) ?? _jumpStartClip ?? _idleClip;
		_jumpFloatBackClip = Pick( "ACT_MP_JUMP_FLOAT", backMods ) ?? _jumpFloatClip;
		_jumpLandLowClip = Pick( "ACT_MP_JUMP_LAND_LOW", fwdMods ) ?? Pick( "ACT_MP_JUMP_LAND_LOW" );
		_jumpLandMedClip = Pick( "ACT_MP_JUMP_LAND_MEDIUM", fwdMods ) ?? Pick( "ACT_MP_JUMP_LAND_MEDIUM" );
		_jumpLandHighClip = Pick( "ACT_MP_JUMP_LAND_HIGH", fwdMods ) ?? Pick( "ACT_MP_JUMP_LAND_HIGH" );
		_jumpLandClip = Pick( "ACT_MP_JUMP_LAND", fwdMods ) ?? Pick( "ACT_MP_JUMP_LAND" ) ?? _jumpLandLowClip;
		_wallClimbClip = Pick( "ACT_MP_WALLRUN_UP" )
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "wallrun_up", StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "whip", StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "sword", StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "katana", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_mantleIdleClip = Pick( "ACT_MP_MANTLE_IDLE" ) ?? Pick( "ACT_MP_WALLHANG_IDLE" );
		_mantleBelowClip = Pick( "ACT_MP_MANTLE_BELOW" );
		_mantleLevelClip = Pick( "ACT_MP_MANTLE_LEVEL" ) ?? _mantleBelowClip;
		_mantleAboveClip = Pick( "ACT_MP_MANTLE_ABOVE" ) ?? _mantleLevelClip;
		_mantleHighClip = Pick( "ACT_MP_MANTLE_HIGH" ) ?? _mantleAboveClip;

		_fireGestureClip = Pick( "ACT_MP_ATTACK_STAND_PRIMARYFIRE", mods, delta: true )
			?? Pick( "ACT_GESTURE_RANGE_ATTACK1", mods, delta: true );
		_meleeGestureClip = Pick( "ACT_MP_MELEE_ATTACK1", mods, delta: true )
			?? Pick( "ACT_MP_MELEE_ATTACK1", mods, delta: false );
		_reloadOverlayClip = Pick( "ACT_MP_RELOAD_STAND", mods )
			?? Pick( "ACT_GESTURE_RELOAD", mods );

		var seenChoices = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var choices = new List<(string Name, bool Loop)>();
		void AddChoice( string name, bool loop )
		{
			if ( !string.IsNullOrEmpty( name ) && seenChoices.Add( name ) )
				choices.Add( (name, loop) );
		}
		AddChoice( _idleClip, true );
		AddChoice( _adsIdleClip, true );
		AddChoice( _walkFwdClip, true );
		AddChoice( _walkBackClip, true );
		AddChoice( _runFwdClip, true );
		AddChoice( _runBackClip, true );
		AddChoice( _sprintClip, true );
		AddChoice( _crouchIdleClip, true );
		AddChoice( _crouchFwdClip, true );
		AddChoice( _crouchBackClip, true );
		AddChoice( _slideClip, true );
		AddChoice( _jumpFloatClip, seqs.Get( _jumpFloatClip )?.Looping ?? false );
		AddChoice( _jumpFloatBackClip, seqs.Get( _jumpFloatBackClip )?.Looping ?? false );
		AddChoice( _jumpStartClip, false );
		AddChoice( _jumpStartBackClip, false );
		AddChoice( _jumpLandClip, false );
		AddChoice( _jumpLandLowClip, false );
		AddChoice( _jumpLandMedClip, false );
		AddChoice( _jumpLandHighClip, false );
		AddChoice( _wallClimbClip, true );
		AddChoice( _mantleIdleClip, true );
		AddChoice( _mantleBelowClip, false );
		AddChoice( _mantleLevelClip, false );
		AddChoice( _mantleAboveClip, false );
		AddChoice( _mantleHighClip, false );

		var gestures = new List<string>();
		if ( !string.IsNullOrEmpty( _fireGestureClip ) ) gestures.Add( _fireGestureClip );
		if ( !string.IsNullOrEmpty( _meleeGestureClip ) && seqs.Get( _meleeGestureClip )?.Delta == true )
			gestures.Add( _meleeGestureClip );

		var overlays = new Dictionary<string, IReadOnlyList<string>>( StringComparer.OrdinalIgnoreCase );
		if ( !string.IsNullOrEmpty( _reloadOverlayClip ) )
			overlays["reload"] = [_reloadOverlayClip];

		_anim?.Dispose();
		_anim = new AnimationPlayer
		{
			UseBlendGrids = true,
			UseDeltaGrids = true,
			Gestures = gestures,
			OverlayLayers = overlays,
		};
		_pendingModel = model;
		_pendingWeaponKey = weaponKey;
		_pendingChoices = choices;
		_pendingIdle = _idleClip;

		if ( _anim.Ensure( _renderer, choices, _idleClip ) )
		{
			_builtModel = model;
			_builtWeaponKey = weaponKey;
		}
	}

	private void UpdateBodyTransformAndAnimation( BaseCombatWeapon activeWeapon )
	{
		if ( _anim is not { IsReady: true } || !_bodyObj.IsValid() )
			return;

		var dt = MathF.Max( Time.Delta, 0.0001f );
		var eye = _player.EyeAngles;
		var vel = _player.Velocity;
		var vel2d = vel.WithZ( 0 );
		var speed = vel2d.Length;
		var grounded = _player.IsOnGround;
		var ducked = _player.IsDucking;
		var moveComp = Components.Get<ApexPlayerMovement>();
		var isSliding = moveComp?.IsSliding == true;
		var isClimbing = moveComp?.IsClimbing == true;
		var isHanging = moveComp?.IsHangingLedge == true;
		var isMantling = moveComp?.IsMantling == true;
		var isWallTraversing = isClimbing || isHanging || isMantling;
		var isAiming = activeWeapon is ApexFirearm af && af.Aim > 0.35f;
		var isSprinting = grounded && !ducked && !isSliding && !isWallTraversing && !isAiming
			&& speed > 210f
			&& (!_player.IsProxy && Input.Down( "run" ) || speed > 275f);

		var isMoving = speed > 18f;
		var travelYaw = isMoving ? Rotation.LookAt( vel2d ).Yaw() : eye.yaw;
		var bodyFwdPrev = Rotation.FromYaw( _bodyYaw ).Forward;
		var moveDotPrev = isMoving ? Vector3.Dot( vel2d.Normal, bodyFwdPrev ) : 1f;
		var movingBack = isMoving && moveDotPrev < -0.35f;

		// Goal feet yaw tracking:
		// - While climbing/hanging/mantling: face squarely into the wall so both hands grip the surface!
		// - While sprinting forward: orient legs smoothly toward velocity direction so sprint leans naturally into turns.
		// - While walking/jogging/aiming/airborne: align legs smoothly toward eye yaw.
		// - While stationary: keep feet planted until aim yaw exceeds +/-55 deg, then step smoothly toward eye yaw.
		float goalFeetYaw;
		if ( isWallTraversing && moveComp.WallNormal.WithZ( 0 ).LengthSquared > 0.01f )
		{
			goalFeetYaw = Rotation.LookAt( (-moveComp.WallNormal).WithZ( 0 ).Normal ).Yaw();
			_stationaryGoalYaw = 720f;
		}
		else if ( isSliding )
		{
			goalFeetYaw = travelYaw;
			_stationaryGoalYaw = 720f;
		}
		else if ( isSprinting && !movingBack )
		{
			goalFeetYaw = travelYaw;
			_stationaryGoalYaw = 720f;
		}
		else if ( isMoving || isAiming || !grounded )
		{
			goalFeetYaw = eye.yaw;
			_stationaryGoalYaw = 720f;
		}
		else
		{
			if ( _stationaryGoalYaw > 360f )
				_stationaryGoalYaw = _bodyYaw;
			if ( MathF.Abs( Angles.NormalizeAngle( eye.yaw - _stationaryGoalYaw ) ) > 55f )
				_stationaryGoalYaw = eye.yaw;
			goalFeetYaw = _stationaryGoalYaw;
		}

		// Exponential yaw tracking + clamp so upper torso never twists past +/-65 deg from feet.
		var feetGain = (isMoving || isAiming) ? 10.5f : 7.0f;
		var feetAlpha = 1f - MathF.Exp( -feetGain * dt );
		_bodyYaw = Angles.NormalizeAngle( _bodyYaw + Angles.NormalizeAngle( goalFeetYaw - _bodyYaw ) * feetAlpha );

		var clampedAimYaw = Math.Clamp( Angles.NormalizeAngle( eye.yaw - _bodyYaw ), -65f, 65f );
		if ( !isSliding && MathF.Abs( Angles.NormalizeAngle( eye.yaw - _bodyYaw ) ) > 65f )
			_bodyYaw = Angles.NormalizeAngle( eye.yaw - clampedAimYaw );

		// Smoothed yaw rate & acceleration-limited sprint banking tilt (zero while walking/standing/airborne).
		var rawYawRate = Math.Clamp( Angles.NormalizeAngle( eye.yaw - _lastEyeYaw ) / dt, -360f, 360f );
		_lastEyeYaw = eye.yaw;
		_smoothedYawRate = MathX.Lerp( _smoothedYawRate, rawYawRate, 1f - MathF.Exp( -14f * dt ) );

		var desiredTilt = 0f;
		if ( isSprinting && grounded && speed > 210f )
		{
			var speedFrac = Math.Clamp( (speed - 205f) / 90f, 0f, 1f );
			desiredTilt = speedFrac * Math.Clamp( -_smoothedYawRate / 120f, -1f, 1f );
		}
		// Second-order damped spring matching Apex's sprinttilt accel/maxvel feel.
		const float tiltAccel = 35f;
		const float tiltMaxVel = 6.5f;
		var tiltDiff = desiredTilt - _sprintTiltFrac;
		var brakeDist = MathF.Max( MathF.Abs( tiltDiff ) - MathF.Abs( _sprintTiltVel * dt ), 0f );
		var targetVel = Math.Clamp( MathF.Sqrt( 2f * brakeDist * tiltAccel ) * MathF.Sign( tiltDiff ), -tiltMaxVel, tiltMaxVel );
		var maxVelStep = tiltAccel * dt;
		var prevTiltVel = _sprintTiltVel;
		_sprintTiltVel = Math.Clamp( targetVel, _sprintTiltVel - maxVelStep, _sprintTiltVel + maxVelStep );
		var prevTiltFrac = _sprintTiltFrac;
		_sprintTiltFrac += 0.5f * (prevTiltVel + _sprintTiltVel) * dt;
		if ( (prevTiltFrac - desiredTilt) * (_sprintTiltFrac - desiredTilt) <= 0f && MathF.Abs( _sprintTiltVel ) < 0.12f )
		{
			_sprintTiltFrac = desiredTilt;
			_sprintTiltVel = 0f;
		}
		_sprintTiltFrac = Math.Clamp( _sprintTiltFrac, -1f, 1f );

		_bodyObj.LocalPosition = Vector3.Zero;
		_bodyObj.WorldRotation = Rotation.FromYaw( _bodyYaw );

		// Jump/land state transitions (track peak fall speed for Low/Medium/High landing clips).
		if ( !grounded )
			_airFallSpeed = MathF.Max( _airFallSpeed, -vel.z );

		if ( _wasGrounded && !grounded && vel.z > 55f )
		{
			_jumpStartTimer = 0.34f;
			_jumpStartRestart = true;
			_jumpWasBackward = movingBack;
			_landTimer = 0f;
		}
		else if ( !_wasGrounded && grounded )
		{
			_jumpStartTimer = 0f;
			_landTimer = _airFallSpeed > 420f ? 0.34f : 0.24f;
			_activeLandClip = _airFallSpeed > 460f ? (_jumpLandHighClip ?? _jumpLandMedClip ?? _jumpLandClip)
				: _airFallSpeed > 240f ? (_jumpLandMedClip ?? _jumpLandLowClip ?? _jumpLandClip)
				: (_jumpLandLowClip ?? _jumpLandClip);
			_landRestart = true;
			_airFallSpeed = 0f;
		}
		_wasGrounded = grounded;

		if ( _jumpStartTimer > 0f ) _jumpStartTimer = MathF.Max( 0f, _jumpStartTimer - dt );
		if ( _landTimer > 0f ) _landTimer = MathF.Max( 0f, _landTimer - dt );

		// Recompute forward vs backward travel relative to updated Legend facing
		var bodyFwd = Rotation.FromYaw( _bodyYaw ).Forward;
		var moveDot = isMoving ? Vector3.Dot( vel2d.Normal, bodyFwd ) : 1f;
		movingBack = isMoving && moveDot < -0.35f;

		// Select primary locomotion clip
		string clip;
		var rate = 1f;
		var restart = false;
		if ( isMantling && !string.IsNullOrEmpty( _mantleLevelClip ?? _mantleAboveClip ?? _mantleHighClip ) )
		{
			var hDelta = moveComp.MantleHeightDelta;
			clip = hDelta > 44f ? (_mantleHighClip ?? _mantleAboveClip ?? _mantleLevelClip)
				: hDelta > 20f ? (_mantleAboveClip ?? _mantleLevelClip)
				: hDelta < -6f ? (_mantleBelowClip ?? _mantleLevelClip)
				: (_mantleLevelClip ?? _mantleAboveClip);
			restart = !_wasMantling;
			rate = 1.15f;
		}
		else if ( isHanging && !string.IsNullOrEmpty( _mantleIdleClip ) )
		{
			clip = _mantleIdleClip;
		}
		else if ( isClimbing && !string.IsNullOrEmpty( _wallClimbClip ) )
		{
			clip = _wallClimbClip;
			rate = 1.1f;
		}
		else if ( !grounded )
		{
			if ( _jumpStartTimer > 0f && !string.IsNullOrEmpty( _jumpStartClip ) )
			{
				clip = _jumpWasBackward ? (_jumpStartBackClip ?? _jumpStartClip) : _jumpStartClip;
				restart = _jumpStartRestart;
				_jumpStartRestart = false;
			}
			else
			{
				clip = movingBack ? (_jumpFloatBackClip ?? _jumpFloatClip) : _jumpFloatClip;
			}
		}
		else if ( isSliding )
		{
			clip = _slideClip;
		}
		else if ( ducked )
		{
			clip = isMoving ? (movingBack ? _crouchBackClip : _crouchFwdClip) : _crouchIdleClip;
			if ( isMoving ) rate = Math.Clamp( speed / 110f, 0.55f, 1.6f );
		}
		else if ( isSprinting && !movingBack )
		{
			clip = _sprintClip;
			rate = Math.Clamp( speed / 290f, 0.75f, 1.55f );
		}
		else if ( speed > 135f )
		{
			clip = movingBack ? _runBackClip : _runFwdClip;
			rate = Math.Clamp( speed / 220f, 0.65f, 1.5f );
		}
		else if ( isMoving )
		{
			clip = movingBack ? _walkBackClip : _walkFwdClip;
			rate = Math.Clamp( speed / 115f, 0.55f, 1.5f );
		}
		else if ( _landTimer > 0f && !string.IsNullOrEmpty( _activeLandClip ?? _jumpLandClip ) )
		{
			clip = _activeLandClip ?? _jumpLandClip;
			restart = _landRestart;
			_landRestart = false;
		}
		else
		{
			clip = isAiming ? _adsIdleClip : _idleClip;
		}

		_wasMantling = isMantling;
		if ( !string.IsNullOrEmpty( clip ) )
			_anim.Play( clip, rate: rate, restart: restart );

		// Fire additive shooting gesture whenever the active weapon fires
		if ( activeWeapon.IsValid() )
		{
			if ( activeWeapon != _lastActiveWeapon )
			{
				_lastActiveWeapon = activeWeapon;
				_lastShotStamp = -1f;
				_wasReloading = false;
			}

			var sinceShoot = activeWeapon is ApexFirearm af2 ? af2.SinceLastShot
				: activeWeapon is ApexMeleeWeapon am2 ? am2.SinceLastShot
				: 99f;
			if ( sinceShoot < 0.08f && ( _lastShotStamp < 0f || sinceShoot < _lastShotStamp ) )
			{
				if ( activeWeapon is ApexMeleeWeapon && !string.IsNullOrEmpty( _meleeGestureClip ) )
					_anim.PlayGesture( _meleeGestureClip );
				else if ( !string.IsNullOrEmpty( _fireGestureClip ) )
					_anim.PlayGesture( _fireGestureClip );
			}
			_lastShotStamp = sinceShoot;

			// Upper-body reload overlay
			var reloading = activeWeapon.IsReloading;
			if ( reloading && !_wasReloading && !string.IsNullOrEmpty( _reloadOverlayClip ) )
				_anim.PlayOverlay( "reload", _reloadOverlayClip, restart: true, loop: false );
			else if ( !reloading && _wasReloading )
				_anim.StopOverlay( "reload" );
			_wasReloading = reloading;
		}
		else
		{
			if ( _wasReloading )
			{
				_anim.StopOverlay( "reload" );
				_wasReloading = false;
			}
			_lastActiveWeapon = null;
		}

		// Drive all authentic Apex 3P pose parameters
		_crouchFrac = MathX.Lerp( _crouchFrac, (ducked || isSliding) ? 1f : 0f, 1f - MathF.Exp( -12f * dt ) );
		var finalAimYaw = Math.Clamp( Angles.NormalizeAngle( eye.yaw - _bodyYaw ), -65f, 65f );
		var finalAimPitch = Math.Clamp( Angles.NormalizeAngle( eye.pitch ), -85f, 85f );

		_anim.SetPoseParameter( "aim_yaw", finalAimYaw );
		_anim.SetPoseParameter( "aim_pitch", finalAimPitch );
		_anim.SetPoseParameter( "velocity2D", speed );
		_anim.SetPoseParameter( "CrouchFraction", _crouchFrac );
		_anim.SetPoseParameter( "sprinttilt", _sprintTiltFrac );

		// Fold move_yaw / move_yaw_backward into [-90, +90] with exponential smoothing so strafing/turning never snaps legs.
		float targetMoveYaw = 0f;
		float targetMoveYawBack = 0f;
		if ( isMoving )
		{
			var rel = Angles.NormalizeAngle( travelYaw - _bodyYaw );
			if ( rel < -90f || rel > 90f )
			{
				var back = Angles.NormalizeAngle( rel + 180f );
				targetMoveYaw = -back;
				targetMoveYawBack = back;
			}
			else
			{
				targetMoveYaw = rel;
				targetMoveYawBack = -rel;
			}
		}
		var moveAlpha = 1f - MathF.Exp( -12f * dt );
		_smoothMoveYaw += (targetMoveYaw - _smoothMoveYaw) * moveAlpha;
		_smoothMoveYawBack += (targetMoveYawBack - _smoothMoveYawBack) * moveAlpha;
		_anim.SetPoseParameter( "move_yaw", _smoothMoveYaw );
		_anim.SetPoseParameter( "move_yaw_backward", _smoothMoveYawBack );

		_anim.Tick();
	}

	private void SyncWeaponAttachment( BaseCombatWeapon activeWeapon, bool showBody )
	{
		var wm = activeWeapon.IsValid() ? activeWeapon.WorldModel : null;
		var wmRenderer = wm.IsValid() ? wm.Components.Get<SkinnedModelRenderer>( FindMode.EverythingInSelfAndDescendants ) : null;

		// Detach previous weapon renderer if active weapon changed
		if ( _mergedWeaponRenderer.IsValid() && _mergedWeaponRenderer != wmRenderer )
			ClearMergedWeapon();

		if ( !wmRenderer.IsValid() || !wmRenderer.Model.IsValid() || wmRenderer.Model.IsError )
			return;

		// Apex 3P weapon world models share bone ja_c_propGun with every Legend skeleton -> exact 1:1 hand lock via BoneMergeTarget!
		if ( wmRenderer.Model.Bones.GetBone( "ja_c_propGun" ) is not null && _renderer.Model.Bones.GetBone( "ja_c_propGun" ) is not null )
		{
			if ( wmRenderer.BoneMergeTarget != _renderer )
				wmRenderer.BoneMergeTarget = _renderer;
			wmRenderer.WorldTransform = _renderer.WorldTransform;
			var climbingNow = Components.Get<ApexPlayerMovement>()?.HasActiveClimbState == true;
			wmRenderer.RenderType = climbingNow
				? ModelRenderer.ShadowRenderType.Off
				: (showBody ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.ShadowsOnly);
			_mergedWeaponRenderer = wmRenderer;
		}
		else if ( _mergedWeaponRenderer == wmRenderer )
		{
			ClearMergedWeapon();
		}
	}

	private void ClearMergedWeapon()
	{
		if ( _mergedWeaponRenderer.IsValid() && _mergedWeaponRenderer.BoneMergeTarget == _renderer )
			_mergedWeaponRenderer.BoneMergeTarget = null;
		_mergedWeaponRenderer = null;
	}
}
