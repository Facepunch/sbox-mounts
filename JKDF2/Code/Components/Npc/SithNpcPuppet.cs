using System;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>
/// Sith Engine .PUP/.KEY puppet animator for SithNpc:
/// handles Mode 0..5 switching, velocity-scaled locomotion, TYPE-masked upper-body overlays
/// (firing/flinching without freezing legs), .PUP joint aim-pitch (sithActor_SetHeadPYR),
/// .KEY marker callbacks (fire, corpsehit, footsteps, jump, saber), joint amputation,
/// and static final-frame corpses.
/// </summary>
internal sealed class SithNpcPuppet
{
	private const float UpperFadeInSeconds = 0.06f;
	private const float UpperFadeOutSeconds = 0.14f;
	private const uint UpperBodyNodeMask = 0x0Fu; // torso (1) | larm (2) | rarm (4) | head (8)

	private readonly SithNpc _npc;
	private Model3do _model3do;
	private PupFile _pup;
	private string _model3doName;
	private string _puppetName;
	private float _unitScale = 400f;

	private readonly List<(int NodeIndex, GameObject BoneGo, uint NodeType)> _allBones = [];
	private readonly Dictionary<int, GameObject> _boneByNode = [];
	private readonly List<(int NodeIndex, GameObject BoneGo, float Weight)> _aimPitchBones = [];
	private readonly HashSet<int> _amputatedNodes = [];

	private SkinnedModelRenderer _renderer;
	private string _currentBaseClip = string.Empty;
	private float _currentBaseRate = 1f;
	private bool _currentBaseLoop = true;
	private KeyFile _baseKey;
	private float _prevBaseFrame = -1f;

	// Full-body action lock (victory, death, fidget, jump).
	private string _fullBodyActionClip;
	private float _fullBodyActionUntil;
	private bool _fullBodyHoldLastFrame;

	// Decoupled upper-body overlay (fire, fire2, hit, activate, choke — TYPE & node.Type).
	private KeyFile _upperKey;
	private string _upperClipName;
	private float _upperTime;
	private float _upperDuration;
	private float _upperWeight;
	private bool _upperFadingOut;
	private float _prevUpperFrame = -1f;
	private readonly HashSet<int> _upperAffectedNodes = [];

	// Procedural aim pitch (degrees; positive = look up, matching Sith pitch sign).
	private float _currentAimPitch;
	private float _targetAimPitch;
	private float _minHeadPitch = -60f;
	private float _maxHeadPitch = 60f;

	// Turret joint aiming (.PUP joint 8 = TURRETYAW, joint 7 = TURRETPITCH).
	private int _turretYawNode = -1;
	private int _turretPitchNode = -1;
	private bool _hasTurretAim;
	private float _turretYawDeg;
	private float _turretPitchDeg;

	// Idle fidget timer (OpenJKDF2 sithPuppet_PlayFidgetMode: 30s).
	private float _idleStandElapsed;

	public int ArmedMode { get; private set; }
	public string CurrentBaseClip => _currentBaseClip;
	public bool HasTurretJoints => _turretYawNode >= 0 || _turretPitchNode >= 0;
	public bool IsPlayingFullBodyAction => !string.IsNullOrEmpty( _fullBodyActionClip ) && Time.Now < _fullBodyActionUntil;
	public float BaseClipDuration => _renderer.IsValid() ? _renderer.Sequence.Duration : 0f;

	public bool HasDelayedMarker( string submode, int markerType )
	{
		var resolved = ResolveClip( ArmedMode, submode ) ?? ResolveClip( 0, submode );
		var key = LoadKeyForClip( resolved );
		if ( key is null || key.Markers.Length == 0 )
			return false;

		for ( int i = 0; i < key.Markers.Length; i++ )
		{
			if ( key.Markers[i].Type == markerType && key.Markers[i].Frame > 0.01f )
				return true;
		}
		return false;
	}

	public event Action<int> OnMarker;

	public SithNpcPuppet( SithNpc npc )
	{
		_npc = npc;
	}

	public void Initialize(
		SithMount mount,
		SkinnedModelRenderer renderer,
		string model3doName,
		string puppetName,
		float minHeadPitch,
		float maxHeadPitch )
	{
		_renderer = renderer;
		_model3doName = model3doName;
		_puppetName = puppetName;
		_unitScale = mount?.UnitScale ?? 400f;
		_minHeadPitch = Math.Clamp( minHeadPitch, -80f, 0f );
		_maxHeadPitch = Math.Clamp( maxHeadPitch, 0f, 80f );

		_allBones.Clear();
		_boneByNode.Clear();
		_aimPitchBones.Clear();
		_amputatedNodes.Clear();
		_turretYawNode = -1;
		_turretPitchNode = -1;
		_hasTurretAim = false;
		_turretYawDeg = 0f;
		_turretPitchDeg = 0f;

		if ( !_renderer.IsValid() )
			return;

		_renderer.UseAnimGraph = false;
		_renderer.CreateBoneObjects = true;
		_renderer.Sequence.Blending = true;

		if ( mount is not null )
		{
			_model3do = !string.IsNullOrWhiteSpace( model3doName ) ? mount.TryLoadModel3do( model3doName ) : null;
			_pup = !string.IsNullOrWhiteSpace( puppetName )
				? mount.TryLoadPuppet( puppetName )
				: (_model3do is not null
					? mount.GetPuppetsForModel( model3doName, _model3do.HierarchyNodes.Length ).FirstOrDefault()
					: null);
		}

		BuildBoneCaches();
		PlayBaseClip( ResolveClip( 0, "stand" ), loop: true, rate: 1f, restart: true );
	}

	private void BuildBoneCaches()
	{
		if ( !_renderer.IsValid() || _model3do is null )
			return;

		var usedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < _model3do.HierarchyNodes.Length; i++ )
		{
			var node = _model3do.HierarchyNodes[i];
			var raw = string.IsNullOrWhiteSpace( node?.Name ) ? $"node_{i}" : node.Name;
			var unique = raw;
			int suffix = 1;
			while ( !usedNames.Add( unique ) )
				unique = $"{raw}_{suffix++}";

			var boneGo = _renderer.GetBoneObject( unique );
			if ( !boneGo.IsValid() )
				continue;

			uint nodeType = node?.Type ?? 0u;
			_allBones.Add( (i, boneGo, nodeType) );
			_boneByNode[i] = boneGo;
		}

		// Map .PUP aim-pitch joints (sithActor_SetHeadPYR): Neck(1)=0.5, Torso(2)=0.5, PrimaryWeapJoint(5)=0.3, SecondaryWeapJoint(6)=0.3.
		// Guard with (node.Type & 0x0F) != 0 so buggy 1997 .PUP entries (e.g. st.pup 1=5 pointing at stlfoot) never twist legs!
		if ( _pup is not null )
		{
			TryAddAimPitchJoint( 1, 0.5f );
			TryAddAimPitchJoint( 2, 0.5f );
			TryAddAimPitchJoint( 5, 0.3f );
			TryAddAimPitchJoint( 6, 0.3f );

			// Map turret aim joints: 8 = TURRETYAW (head), 7 = TURRETPITCH (barrel).
			if ( _pup.Joints.TryGetValue( 8, out int yawIdx ) && _boneByNode.ContainsKey( yawIdx ) )
				_turretYawNode = yawIdx;
			if ( _pup.Joints.TryGetValue( 7, out int pitchIdx ) && _boneByNode.ContainsKey( pitchIdx ) )
				_turretPitchNode = pitchIdx;
		}
	}

	private void TryAddAimPitchJoint( int pupJointType, float weight )
	{
		if ( _pup is null || !_pup.Joints.TryGetValue( pupJointType, out int nodeIdx ) )
			return;

		if ( (uint)nodeIdx >= (uint)_model3do.HierarchyNodes.Length )
			return;

		// Only allow upper-body nodes (torso/arms/head) to receive aim pitch.
		var node = _model3do.HierarchyNodes[nodeIdx];
		if ( node is null || (node.Type & UpperBodyNodeMask) == 0u )
			return;

		if ( _boneByNode.TryGetValue( nodeIdx, out var boneGo ) && boneGo.IsValid() )
		{
			for ( int i = 0; i < _aimPitchBones.Count; i++ )
			{
				if ( _aimPitchBones[i].NodeIndex == nodeIdx )
					return;
			}

			_aimPitchBones.Add( (nodeIdx, boneGo, weight) );
		}
	}

	public void SetArmedMode( int mode )
	{
		ArmedMode = Math.Clamp( mode, 0, 2 );
	}

	public void SetAimPitchTarget( float pitchDegrees )
	{
		_targetAimPitch = Math.Clamp( pitchDegrees, _minHeadPitch, _maxHeadPitch );
	}

	public void SetTurretAim( float yawDegrees, float pitchDegrees )
	{
		_hasTurretAim = true;
		_turretYawDeg = yawDegrees;
		_turretPitchDeg = pitchDegrees;
	}

	public bool TryGetPrimaryWeaponBoneTransform( out Transform worldTransform )
	{
		worldTransform = default;
		if ( _pup is not null && _pup.Joints.TryGetValue( 3, out int nodeIdx ) &&
			_boneByNode.TryGetValue( nodeIdx, out var boneGo ) && boneGo.IsValid() )
		{
			worldTransform = boneGo.WorldTransform;
			return true;
		}

		return false;
	}

	public bool TryGetJointBoneTransform( int pupJointType, out Transform worldTransform )
	{
		worldTransform = default;
		if ( _pup is not null && _pup.Joints.TryGetValue( pupJointType, out int nodeIdx ) &&
			_boneByNode.TryGetValue( nodeIdx, out var boneGo ) && boneGo.IsValid() )
		{
			worldTransform = boneGo.WorldTransform;
			return true;
		}

		return false;
	}

	public string ResolveClip( int mode, string submode )
	{
		if ( !_renderer.IsValid() || _renderer.Model is null || string.IsNullOrWhiteSpace( submode ) )
			return null;

		if ( mode > 0 )
		{
			var prefixed = FindAnimationName( $"m{mode}_{submode}" );
			if ( prefixed is not null )
				return prefixed;

			if ( _pup is not null && _pup.ModeParents.TryGetValue( mode, out int parentMode ) && parentMode > 0 )
			{
				var parentPrefixed = FindAnimationName( $"m{parentMode}_{submode}" );
				if ( parentPrefixed is not null )
					return parentPrefixed;
			}
		}

		return FindAnimationName( submode );
	}

	public bool HasSubmode( int mode, string submode ) => ResolveClip( mode, submode ) is not null;

	/// <summary>
	/// Updates locomotion animation selection and playback rate on host (and applies overlays/aim-pitch/amputations).
	/// </summary>
	public void UpdateLocomotion(
		Vector3 worldVelocity,
		Rotation worldRotation,
		bool isGrounded,
		bool isCrouching,
		bool isTurningInPlace,
		float turnSign,
		bool isDying )
	{
		if ( !_renderer.IsValid() )
			return;

		PollBaseMarkers();

		if ( isDying )
		{
			_targetAimPitch = 0f;
			ClearUpperOverlayImmediate();
			ApplyProceduralBonePass();
			return;
		}

		if ( IsPlayingFullBodyAction )
		{
			UpdateUpperOverlay( Time.Delta );
			ApplyProceduralBonePass();
			return;
		}

		if ( !string.IsNullOrEmpty( _fullBodyActionClip ) )
		{
			_fullBodyActionClip = null;
			_fullBodyHoldLastFrame = false;
		}

		var horizVel = worldVelocity.WithZ( 0f );
		float horizSpeed = horizVel.Length;
		string submode;
		float rate = 1f;
		bool loop = true;

		if ( !isGrounded )
		{
			_idleStandElapsed = 0f;
			if ( worldVelocity.z <= -360f && HasSubmode( ArmedMode, "fall" ) )
				submode = "fall";
			else if ( worldVelocity.z <= 0f && HasSubmode( ArmedMode, "drop" ) )
				submode = "drop";
			else if ( horizSpeed > 25f && HasSubmode( ArmedMode, "leap" ) )
				submode = "leap";
			else if ( HasSubmode( ArmedMode, "rising" ) )
				submode = "rising";
			else
				submode = "stand";
		}
		else if ( isCrouching )
		{
			_idleStandElapsed = 0f;
			float fwdSpeed = Vector3.Dot( horizVel, worldRotation.Forward );
			submode = fwdSpeed < -10f && HasSubmode( ArmedMode, "crouchback" ) ? "crouchback" : "crouchforward";
			rate = horizSpeed < 10f ? 0.001f : Math.Clamp( horizSpeed / 140f, 0.35f, 1.8f );
		}
		else if ( horizSpeed <= 12f )
		{
			if ( isTurningInPlace )
			{
				_idleStandElapsed = 0f;
				submode = turnSign >= 0f ? "turnleft" : "turnright";
				if ( !HasSubmode( ArmedMode, submode ) )
					submode = "stand";
				else
					rate = 1.15f;
			}
			else
			{
				submode = "stand";
				if ( ArmedMode == 0 )
				{
					_idleStandElapsed += Time.Delta;
					if ( _idleStandElapsed >= 30f )
					{
						_idleStandElapsed = 0f;
						float roll = Game.Random.Float( 0f, 1f );
						if ( roll < 0.3f && TriggerAction( "fidget", 0.5f, allowUpperOverlay: false ) )
							return;
						if ( roll < 0.6f && TriggerAction( "fidget2", 0.5f, allowUpperOverlay: false ) )
							return;
					}
				}
				else
				{
					_idleStandElapsed = 0f;
				}
			}
		}
		else
		{
			_idleStandElapsed = 0f;
			float fwd = Vector3.Dot( horizVel, worldRotation.Forward );
			float right = Vector3.Dot( horizVel, worldRotation.Right );

			if ( MathF.Abs( fwd ) >= MathF.Abs( right ) * 0.85f )
			{
				if ( fwd < -10f && HasSubmode( ArmedMode, "walkback" ) )
				{
					submode = "walkback";
					rate = Math.Clamp( horizSpeed / 180f, 0.35f, 1.8f );
				}
				else if ( horizSpeed >= 195f && HasSubmode( ArmedMode, "run" ) )
				{
					// OpenJKDF2 sithPuppet.c NPC walk->run threshold is 0.5 JKU/s (~200 u/s).
					submode = "run";
					rate = Math.Clamp( horizSpeed / 360f, 0.45f, 1.8f );
				}
				else
				{
					submode = "walk";
					rate = Math.Clamp( horizSpeed / 180f, 0.35f, 1.8f );
				}
			}
			else
			{
				submode = right >= 0f ? "straferight" : "strafeleft";
				if ( !HasSubmode( ArmedMode, submode ) )
					submode = "walk";
				rate = Math.Clamp( horizSpeed / 180f, 0.35f, 1.8f );
			}
		}

		var resolved = ResolveClip( ArmedMode, submode ) ?? ResolveClip( 0, "stand" );
		if ( resolved is not null )
			PlayBaseClip( resolved, loop, rate, restart: false );

		UpdateUpperOverlay( Time.Delta );
		ApplyProceduralBonePass();
	}

	/// <summary>Updates procedural overlays/aim-pitch/amputations on non-host proxy clients.</summary>
	public void UpdateProxy( string syncedBaseClip, bool syncedLoop, float syncedRate, float syncedAimPitch, float syncedTurretYaw = 0f, float syncedTurretPitch = 0f )
	{
		if ( !_renderer.IsValid() )
			return;

		_targetAimPitch = syncedAimPitch;
		if ( HasTurretJoints )
			SetTurretAim( syncedTurretYaw, syncedTurretPitch );
		if ( !string.IsNullOrWhiteSpace( syncedBaseClip ) )
			PlayBaseClip( syncedBaseClip, syncedLoop, syncedRate, restart: false );

		UpdateUpperOverlay( Time.Delta );
		ApplyProceduralBonePass();
	}

	/// <summary>
	/// Triggers an action submode (fire, hit, activate, victory, jump, fidget).
	/// Automatically decouples onto upper-body bones when the .KEY has a partial TYPE mask (e.g., 0xF).
	/// </summary>
	public bool TriggerAction( string submode, float minLockSeconds = 0.25f, bool allowUpperOverlay = true, bool holdLastFrame = false )
	{
		var resolved = ResolveClip( ArmedMode, submode ) ?? ResolveClip( 0, submode );
		if ( string.IsNullOrWhiteSpace( resolved ) )
			return false;

		var key = LoadKeyForClip( resolved );
		bool isPartialKey = allowUpperOverlay &&
			key is not null &&
			_model3do is not null &&
			_allBones.Count > 0 &&
			(key.Type & 0xFFFFu) != 0xFFFFu &&
			key.Type != 0u;

		if ( isPartialKey )
		{
			StartUpperOverlay( resolved, key, minLockSeconds );
			return true;
		}

		if ( !PlayBaseClip( resolved, loop: false, rate: 1f, restart: true ) )
			return false;

		float dur = _renderer.IsValid() && _renderer.Sequence.Duration > 0.05f
			? _renderer.Sequence.Duration
			: minLockSeconds;
		_fullBodyActionClip = resolved;
		_fullBodyActionUntil = Time.Now + MathF.Max( minLockSeconds, dur );
		_fullBodyHoldLastFrame = holdLastFrame;
		return true;
	}

	public float PlayDeath( bool preferDeath2 )
	{
		ClearUpperOverlayImmediate();
		_targetAimPitch = 0f;
		_currentAimPitch = 0f;

		string clip = preferDeath2
			? (ResolveClip( ArmedMode, "death2" ) ?? ResolveClip( 0, "death2" ) ?? ResolveClip( 0, "death" ))
			: (ResolveClip( ArmedMode, "death" ) ?? ResolveClip( 0, "death" ) ?? ResolveClip( 0, "death2" ));

		if ( !string.IsNullOrWhiteSpace( clip ) && PlayBaseClip( clip, loop: false, rate: 1f, restart: true ) )
		{
			_fullBodyActionClip = clip;
			_fullBodyHoldLastFrame = true;
			float dur = _renderer.Sequence.Duration > 0.1f ? _renderer.Sequence.Duration : 1.0f;
			_fullBodyActionUntil = Time.Now + dur + 10f;
			return Math.Clamp( dur, 0.45f, 4.5f );
		}

		return 0.75f;
	}

	/// <summary>
	/// Mirrors OpenJKDF2 AmputateJoint(victim, pupJointType): hides joint 3 ("weapon") or joint 5 ("rarm").
	/// Uses model bodygroups when available AND collapses bone scale as an immediate fallback for hotloaded caches.
	/// </summary>
	public void AmputateJoint( int pupJointType )
	{
		if ( !_renderer.IsValid() || _renderer.Model is null )
			return;

		string groupName = pupJointType switch
		{
			3 => "weapon",
			5 => "rarm",
			_ => null
		};

		bool hidByBodyGroup = false;
		if ( !string.IsNullOrWhiteSpace( groupName ) && _renderer.Model.Parts is { } parts )
		{
			foreach ( var part in parts.All )
			{
				if ( part.Name.Equals( groupName, StringComparison.OrdinalIgnoreCase ) )
				{
					_renderer.BodyGroups &= ~part.Mask;
					hidByBodyGroup = true;
					break;
				}
			}
		}

		// If amputating the right arm (joint 5), also hide the held weapon (joint 3).
		if ( pupJointType == 5 )
			AmputateJoint( 3 );

		if ( _pup is not null && _model3do is not null && _pup.Joints.TryGetValue( pupJointType, out int rootIdx ) )
		{
			if ( !hidByBodyGroup )
				CollectSubtreeIndices( rootIdx, _amputatedNodes );
		}
	}

	/// <summary>Spawns a lightweight persistent corpse frozen on the death clip's final frame.</summary>
	public GameObject SpawnStaticCorpse( Vector3 worldPos, Rotation worldRot, float visualLocalZ, float lifetimeSeconds = 25f )
	{
		if ( !_renderer.IsValid() || _renderer.Model is null || _npc.Scene is null )
			return null;

		var corpseGo = new GameObject( true, $"{_npc.DisplayName} (Corpse)" )
		{
			WorldPosition = worldPos,
			WorldRotation = worldRot,
			NetworkMode = NetworkMode.Object
		};
		corpseGo.Tags.Add( "removable", "noclip", "corpse" );

		var visual = new GameObject( corpseGo, true, "Model" )
		{
			LocalPosition = Vector3.Up * visualLocalZ
		};

		var mr = visual.AddComponent<SkinnedModelRenderer>();
		mr.Model = _renderer.Model;
		mr.UseAnimGraph = false;
		mr.BodyGroups = _renderer.BodyGroups;

		var clip = !string.IsNullOrWhiteSpace( _currentBaseClip ) ? _currentBaseClip : (ResolveClip( 0, "death" ) ?? "death");
		mr.Sequence.Name = clip;
		mr.Sequence.Looping = false;
		mr.Sequence.Blending = false;
		mr.Sequence.TimeNormalized = 1f;
		mr.PlaybackRate = 0f;

		// Preserve fallback bone-scale amputations if the cached model lacked bodygroups.
		if ( _amputatedNodes.Count > 0 && _model3do is not null )
		{
			mr.CreateBoneObjects = true;
			var usedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			for ( int i = 0; i < _model3do.HierarchyNodes.Length; i++ )
			{
				var raw = string.IsNullOrWhiteSpace( _model3do.HierarchyNodes[i]?.Name ) ? $"node_{i}" : _model3do.HierarchyNodes[i].Name;
				var unique = raw;
				int suffix = 1;
				while ( !usedNames.Add( unique ) )
					unique = $"{raw}_{suffix++}";

				if ( _amputatedNodes.Contains( i ) && mr.GetBoneObject( unique ) is { IsValid: true } bgo )
				{
					bgo.Flags |= GameObjectFlags.ProceduralBone;
					bgo.LocalScale = Vector3.Zero;
				}
			}
		}

		var cleanup = corpseGo.AddComponent<SithTemporaryCleanup>();
		cleanup.Lifetime = lifetimeSeconds;
		corpseGo.NetworkSpawn( true, null );
		return corpseGo;
	}

	private void StartUpperOverlay( string resolvedClip, KeyFile key, float minDuration )
	{
		float fps = key.Fps > 0f ? key.Fps : 15f;
		float keyDur = MathF.Max( (key.FrameCount - 1) / fps, 1f / fps );

		_upperKey = key;
		_upperClipName = resolvedClip;
		_upperTime = 0f;
		_upperDuration = MathF.Max( minDuration, keyDur );
		_upperFadingOut = false;
		_prevUpperFrame = -0.001f;
		if ( _upperWeight < 0.01f )
			_upperWeight = 0f;

		_upperAffectedNodes.Clear();
		foreach ( var (nodeIdx, _, nodeType) in _allBones )
		{
			if ( (nodeType & key.Type) != 0u )
				_upperAffectedNodes.Add( nodeIdx );
		}

		// Fire frame-0 markers immediately (stfire.key/iofire.key place marker 3 at frame 0.0!).
		DispatchMarkersInRange( key, -0.001f, 0.001f );
		_prevUpperFrame = 0.001f;
	}

	private void UpdateUpperOverlay( float dt )
	{
		if ( _upperKey is null )
			return;

		if ( _upperFadingOut )
		{
			_upperWeight = MathF.Max( 0f, _upperWeight - dt / UpperFadeOutSeconds );
			if ( _upperWeight <= 0.001f )
				ClearUpperOverlayImmediate();
			return;
		}

		if ( _upperWeight < 1f )
			_upperWeight = MathF.Min( 1f, _upperWeight + dt / UpperFadeInSeconds );

		_upperTime += dt;
		float fps = _upperKey.Fps > 0f ? _upperKey.Fps : 15f;
		float currFrame = Math.Clamp( _upperTime * fps, 0f, Math.Max( 0, _upperKey.FrameCount - 1 ) );
		DispatchMarkersInRange( _upperKey, _prevUpperFrame, currFrame );
		_prevUpperFrame = currFrame;

		if ( _upperTime >= _upperDuration )
			_upperFadingOut = true;
	}

	private void ClearUpperOverlayImmediate()
	{
		foreach ( var (nodeIdx, boneGo, _) in _allBones )
		{
			if ( !boneGo.IsValid() || _amputatedNodes.Contains( nodeIdx ) )
				continue;

			boneGo.Flags &= ~GameObjectFlags.ProceduralBone;
		}

		_upperKey = null;
		_upperClipName = null;
		_upperWeight = 0f;
		_upperFadingOut = false;
		_prevUpperFrame = -1f;
		_upperAffectedNodes.Clear();
	}

	private void ApplyProceduralBonePass()
	{
		if ( !_renderer.IsValid() || _model3do is null || _allBones.Count == 0 )
			return;

		_currentAimPitch = _currentAimPitch.LerpTo( _targetAimPitch, Math.Clamp( Time.Delta * 12f, 0f, 1f ) );
		bool applyPitch = MathF.Abs( _currentAimPitch ) > 0.35f && _aimPitchBones.Count > 0;
		bool applyUpper = _upperKey is not null && _upperWeight > 0.001f && _upperAffectedNodes.Count > 0;

		float upperFrame = 0f;
		float baseFrame = 0f;
		if ( applyUpper )
		{
			float fps = _upperKey.Fps > 0f ? _upperKey.Fps : 15f;
			upperFrame = Math.Clamp( _upperTime * fps, 0f, Math.Max( 0, _upperKey.FrameCount - 1 ) );
		}

		if ( applyUpper || applyPitch )
			baseFrame = ComputeCurrentBaseKeyFrame();

		// 1. Reset non-affected, non-amputated bones back to native sequence control.
		foreach ( var (nodeIdx, boneGo, _) in _allBones )
		{
			if ( !boneGo.IsValid() )
				continue;

			if ( _amputatedNodes.Contains( nodeIdx ) )
			{
				boneGo.Flags |= GameObjectFlags.ProceduralBone;
				boneGo.LocalScale = Vector3.Zero;
				continue;
			}

			bool isUpper = applyUpper && _upperAffectedNodes.Contains( nodeIdx );
			bool isPitch = applyPitch && IsAimPitchNode( nodeIdx );
			bool isTurretYaw = _hasTurretAim && nodeIdx == _turretYawNode;
			bool isTurretPitch = _hasTurretAim && nodeIdx == _turretPitchNode;
			if ( !isUpper && !isPitch && !isTurretYaw && !isTurretPitch )
			{
				boneGo.Flags &= ~GameObjectFlags.ProceduralBone;
				continue;
			}

			Transform pose;
			if ( isUpper )
			{
				var upperTx = EvaluateNodeFromKey( _upperKey, nodeIdx, upperFrame );
				if ( _upperWeight < 0.999f )
				{
					var baseTx = EvaluateNodeFromKey( _baseKey, nodeIdx, baseFrame );
					pose = new Transform(
						Vector3.Lerp( baseTx.Position, upperTx.Position, _upperWeight ),
						Rotation.Slerp( baseTx.Rotation, upperTx.Rotation, _upperWeight ),
						Vector3.One );
				}
				else
				{
					pose = upperTx;
				}
			}
			else
			{
				pose = EvaluateNodeFromKey( _baseKey, nodeIdx, baseFrame );
			}

			if ( isTurretYaw )
				pose.Rotation = Rotation.FromYaw( _turretYawDeg ) * pose.Rotation;
			if ( isTurretPitch )
				pose.Rotation = Rotation.FromPitch( -_turretPitchDeg ) * pose.Rotation;
			if ( isPitch )
			{
				float w = GetAimPitchWeight( nodeIdx );
				// Negative S&box pitch pitches nose upward (matching Sith +pitch up).
				pose.Rotation = Rotation.FromPitch( -_currentAimPitch * w ) * pose.Rotation;
			}

			boneGo.Flags |= GameObjectFlags.ProceduralBone;
			boneGo.LocalTransform = pose;
		}
	}

	private bool IsAimPitchNode( int nodeIdx )
	{
		for ( int i = 0; i < _aimPitchBones.Count; i++ )
		{
			if ( _aimPitchBones[i].NodeIndex == nodeIdx )
				return true;
		}
		return false;
	}

	private float GetAimPitchWeight( int nodeIdx )
	{
		for ( int i = 0; i < _aimPitchBones.Count; i++ )
		{
			if ( _aimPitchBones[i].NodeIndex == nodeIdx )
				return _aimPitchBones[i].Weight;
		}
		return 0f;
	}

	private void PollBaseMarkers()
	{
		if ( _baseKey is null || _baseKey.Markers.Length == 0 || !_renderer.IsValid() )
			return;

		float currFrame = ComputeCurrentBaseKeyFrame();
		if ( _prevBaseFrame < 0f )
		{
			DispatchMarkersInRange( _baseKey, -0.001f, currFrame );
			_prevBaseFrame = currFrame;
			return;
		}

		if ( _currentBaseLoop && currFrame < _prevBaseFrame )
		{
			DispatchMarkersInRange( _baseKey, _prevBaseFrame, _baseKey.FrameCount );
			DispatchMarkersInRange( _baseKey, -0.001f, currFrame );
		}
		else if ( currFrame > _prevBaseFrame )
		{
			DispatchMarkersInRange( _baseKey, _prevBaseFrame, currFrame );
		}

		_prevBaseFrame = currFrame;
	}

	private void DispatchMarkersInRange( KeyFile key, float prevFrame, float currFrame )
	{
		if ( key is null || key.Markers.Length == 0 )
			return;

		for ( int i = 0; i < key.Markers.Length; i++ )
		{
			var m = key.Markers[i];
			if ( m.Frame > prevFrame && m.Frame <= currFrame )
				OnMarker?.Invoke( m.Type );
		}
	}

	private float ComputeCurrentBaseKeyFrame()
	{
		if ( _baseKey is null || _baseKey.FrameCount <= 1 || !_renderer.IsValid() )
			return 0f;

		float norm = _renderer.Sequence.TimeNormalized;
		if ( _renderer.Sequence.Looping )
			norm -= MathF.Floor( norm );
		else
			norm = Math.Clamp( norm, 0f, 1f );

		return Math.Clamp( norm * (_baseKey.FrameCount - 1), 0f, _baseKey.FrameCount - 1 );
	}

	private Transform EvaluateNodeFromKey( KeyFile key, int nodeIdx, float frame )
	{
		var node = _model3do.HierarchyNodes[nodeIdx];
		var bindPos = node?.Position ?? Vector3.Zero;
		var bindRot = node?.Rotation ?? Vector3.Zero;
		if ( key is null || key.Nodes.Length == 0 )
			return SithMount.ToSboxTransform( SithMatrix34.Build( bindRot, bindPos ), _unitScale );

		var (pos, rot) = key.EvaluateNode( nodeIdx, frame, bindPos, bindRot );
		return SithMount.ToSboxTransform( SithMatrix34.Build( rot, pos ), _unitScale );
	}

	private bool PlayBaseClip( string clipName, bool loop, float rate, bool restart )
	{
		if ( !_renderer.IsValid() || _renderer.Model is null || string.IsNullOrWhiteSpace( clipName ) )
			return false;

		float effRate = rate <= 0.01f ? 0.0001f : rate;
		if ( !restart &&
			_currentBaseClip.Equals( clipName, StringComparison.OrdinalIgnoreCase ) &&
			_currentBaseLoop == loop )
		{
			_renderer.PlaybackRate = effRate;
			_currentBaseRate = rate;
			return true;
		}

		var resolved = FindAnimationName( clipName );
		if ( resolved is null )
			return false;

		_renderer.UseAnimGraph = false;
		_renderer.Sequence.Name = resolved;
		if ( restart || !_currentBaseClip.Equals( resolved, StringComparison.OrdinalIgnoreCase ) )
		{
			_renderer.Sequence.Time = 0f;
			_prevBaseFrame = -0.001f;
		}
		_renderer.Sequence.Looping = loop;
		_renderer.Sequence.Blending = !restart || loop;
		_renderer.PlaybackRate = effRate;

		_currentBaseClip = resolved;
		_currentBaseLoop = loop;
		_currentBaseRate = rate;
		_baseKey = LoadKeyForClip( resolved );
		return true;
	}

	private KeyFile LoadKeyForClip( string clipName )
	{
		var mount = _npc.ContentMount;
		if ( mount is null || string.IsNullOrWhiteSpace( clipName ) )
			return null;

		int nodeCount = _model3do?.HierarchyNodes.Length ?? 18;
		var keyName = mount.ResolveClipKeyFileName( _model3doName, clipName, _puppetName, nodeCount );
		return !string.IsNullOrWhiteSpace( keyName ) ? mount.TryLoadKeyframe( keyName ) : null;
	}

	private string FindAnimationName( string clipName )
	{
		if ( !_renderer.IsValid() || _renderer.Model is null || string.IsNullOrWhiteSpace( clipName ) )
			return null;

		foreach ( var n in _renderer.Model.AnimationNames )
		{
			if ( n.Equals( clipName, StringComparison.OrdinalIgnoreCase ) )
				return n;
		}

		return null;
	}

	private void CollectSubtreeIndices( int rootIdx, HashSet<int> result )
	{
		if ( _model3do is null || (uint)rootIdx >= (uint)_model3do.HierarchyNodes.Length || !result.Add( rootIdx ) )
			return;

		for ( int i = 0; i < _model3do.HierarchyNodes.Length; i++ )
		{
			if ( _model3do.HierarchyNodes[i] is { } n && n.ParentIndex == rootIdx && i != rootIdx )
				CollectSubtreeIndices( i, result );
		}
	}
}

/// <summary>Auto-despawns temporary corpses, severed limbs, and unheld weapon drops after a lifetime.</summary>
[Hide]
[Library( "sith_temp_cleanup" )]
public sealed class SithTemporaryCleanup : Component
{
	[Property] public float Lifetime { get; set; } = 30f;
	[Property] public bool CancelIfHeldWeapon { get; set; }

	private TimeUntil _expire;

	protected override void OnStart()
	{
		_expire = MathF.Max( 1f, Lifetime );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost )
			return;

		if ( CancelIfHeldWeapon && Components.Get<BaseCombatWeapon>() is { IsValid: true, IsHeld: true } )
		{
			Destroy();
			return;
		}

		if ( _expire )
			GameObject.Destroy();
	}
}
