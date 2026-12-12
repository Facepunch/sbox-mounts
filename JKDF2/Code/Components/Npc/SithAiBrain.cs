using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>
/// Clean-room OpenJKDF2 AI runtime (sithAI.c) running inside SithNpc.Think().
/// Drives concurrent mode-gated instincts, event dispatch, smooth yaw/pitch tracking,
/// cached sight/stealth checks, LKP memory, and NavMesh/fallback movement.
/// </summary>
internal sealed class SithAiBrain
{
	private sealed class InstinctSlot( AiInstinctEntry entry, ISithInstinct handler )
	{
		public AiInstinctEntry Entry { get; } = entry;
		public ISithInstinct Handler { get; } = handler;
		public SithInstinctState State { get; } = new();
	}

	private readonly SithNpc _npc;
	private readonly List<InstinctSlot> _slots = [];
	private SithActorTemplate _actorTemplate;
	private float _unitScale = 400f;

	// Movement & facing state.
	private Vector3 _goalLookDir = Vector3.Forward;
	private bool _hasGoalLookDir;
	private GameObject _faceMoveTarget;
	private Vector3 _moveDest;
	private float _moveSpeedUnits;
	private float _moveStopDist = 20f;
	private bool _usingFallbackMove;
	private float _moveLockUntil;
	private float _prevYaw;
	private float _lastProgressTime;
	private Vector3 _lastProgressPos;
	private float _lastTargetSightTime = -1f;
	private float _lastMoveSightTime = -1f;
	private bool _hasPendingJump;
	private Vector3 _pendingJumpVel;

	public SithNpc Npc => _npc;
	public AiFile AiClass { get; private set; }
	public SithActorTemplate ActorTemplate => _actorTemplate;
	public float UnitScale => _unitScale;

	public SithAiMode Modes { get; private set; } = SithAiMode.Searching;
	public Vector3 HomePosition { get; private set; }
	public Vector3 HomeForward { get; private set; } = Vector3.Forward;

	public GameObject CombatTarget { get; set; }
	public GameObject MoveTarget { get; set; }
	public GameObject FleeTarget { get; set; }

	public Vector3 TargetLastKnownPos { get; set; }
	public float TargetLastSeenTime { get; set; }
	public SithSightStatus LastTargetSightStatus { get; private set; } = SithSightStatus.Occluded;
	public float LastTargetDistanceJku { get; private set; }

	public Vector3 MoveLastKnownPos { get; set; }
	public float MoveLastSeenTime { get; set; }
	public SithSightStatus LastMoveSightStatus { get; private set; } = SithSightStatus.Occluded;
	public float LastMoveDistanceJku { get; private set; }

	public Vector3 CurrentMoveDirection { get; private set; } = Vector3.Forward;
	public float SharedAttackCooldownUntil { get; set; }
	public bool IsCrouching { get; set; }
	public bool IsBlockingSaber { get; set; }
	public float TurretYaw { get; set; }
	public float TurretPitch { get; set; }
	public bool IsTurretBerserk { get; set; }
	public float YawRateDegreesPerSec { get; private set; }
	public bool IsTurningInPlace => Modes.HasFlag( SithAiMode.Turning ) && !Modes.HasFlag( SithAiMode.Moving );
	public float TurnSign { get; private set; }
	public Vector3 FallbackVelocity { get; private set; }

	public SithAiBrain( SithNpc npc )
	{
		_npc = npc;
	}

	public void Initialize( SithMount mount, SithActorTemplate actorTemplate, AiFile aiFile, bool startSleeping )
	{
		_actorTemplate = actorTemplate;
		_unitScale = mount?.UnitScale ?? 400f;
		HomePosition = _npc.WorldPosition;
		HomeForward = _npc.WorldRotation.Forward.WithZ( 0f ).LengthSquared > 1e-4f
			? _npc.WorldRotation.Forward.WithZ( 0f ).Normal
			: Vector3.Forward;
		_prevYaw = _npc.WorldRotation.Yaw();

		LoadAiClass( aiFile, startSleeping );
	}

	/// <summary>Loads or hot-swaps the active .AI class (matching OpenJKDF2 AISetClass).</summary>
	public void LoadAiClass( AiFile aiFile, bool startSleeping = false )
	{
		AiClass = aiFile;
		_slots.Clear();

		float now = Time.Now;
		if ( aiFile is not null )
		{
			int maxSlots = Math.Min( 16, aiFile.Entries.Count );
			for ( int i = 0; i < maxSlots; i++ )
			{
				var entry = aiFile.Entries[i];
				var handler = SithAiInstinctRegistry.Resolve( entry.Name );
				if ( handler is null )
					continue;

				var slot = new InstinctSlot( entry, handler );
				slot.State.Reset( now + Game.Random.Float( 0.05f, 0.25f ) );
				_slots.Add( slot );
			}
		}

		var oldModes = Modes;
		Modes = startSleeping ? (SithAiMode.Sleeping | SithAiMode.Searching) : SithAiMode.Searching;
		IsCrouching = false;
		IsBlockingSaber = false;
		CombatTarget = null;
		MoveTarget = null;
		FleeTarget = null;
		StopMovement();

		if ( oldModes != Modes )
			EmitEvent( SithAiEvent.ModeChanged, new SithAiEventData { OldModes = oldModes } );
	}

	public void SetModes( SithAiMode add, SithAiMode remove = SithAiMode.None )
	{
		var old = Modes;
		Modes = (Modes | add) & ~remove;
		if ( Modes != old )
			EmitEvent( SithAiEvent.ModeChanged, new SithAiEventData { OldModes = old } );
	}

	public void WakeFromSleep()
	{
		if ( Modes.HasFlag( SithAiMode.Sleeping ) )
			SetModes( SithAiMode.None, SithAiMode.Sleeping );
	}

	public void ForceFleeFrom( GameObject threat )
	{
		FleeTarget = threat;
		SetModes( SithAiMode.Fleeing, SithAiMode.Attacking | SithAiMode.Searching | SithAiMode.Sleeping );
	}

	public void Tick( float dt )
	{
		if ( Modes.HasFlag( SithAiMode.Disabled ) )
		{
			FallbackVelocity = Vector3.Zero;
			return;
		}

		// Mirror OpenJKDF2 sithRender_RenderThing wakeup: sleeping map NPCs wake once any player has clear view of them.
		if ( Modes.HasFlag( SithAiMode.Sleeping ) )
		{
			TryWakeFromPlayerSight();
			FallbackVelocity = Vector3.Zero;
			return;
		}

		UpdateTurning( dt );
		UpdateAimPitch();
		UpdateMovementMonitoring( dt );
		RunInstinctPoll();
	}

	public void EmitEvent( SithAiEvent evt, in SithAiEventData initialData )
	{
		if ( Modes.HasFlag( SithAiMode.Disabled ) )
			return;

		// Match sithAI_EmitEvent: while SLEEPING, only SOUND (0x2) wakes the actor; all other events return immediately.
		if ( Modes.HasFlag( SithAiMode.Sleeping ) )
		{
			if ( evt != SithAiEvent.Sound )
				return;

			Modes &= ~SithAiMode.Sleeping;
		}

		var currentEvt = evt;
		var currentData = initialData;
		int chainGuard = 0;

		while ( chainGuard++ < 8 )
		{
			var beforeFlags = Modes;

			for ( int i = 0; i < _slots.Count; i++ )
			{
				var slot = _slots[i];
				if ( slot.State.Disabled || (slot.Handler.TriggerEvents & currentEvt) == 0 )
					continue;

				if ( slot.Handler.Execute( this, slot.Entry, slot.State, currentEvt, currentData ) )
					break;
			}

			if ( Modes == beforeFlags )
				break;

			currentEvt = SithAiEvent.ModeChanged;
			currentData = new SithAiEventData { OldModes = beforeFlags };
		}
	}

	private void RunInstinctPoll()
	{
		float now = Time.Now;
		int restartGuard = 0;
		var emptyData = default( SithAiEventData );

		while ( restartGuard++ < 6 )
		{
			bool restarted = false;

			for ( int i = 0; i < _slots.Count; i++ )
			{
				var slot = _slots[i];
				if ( slot.State.Disabled )
					continue;

				if ( (Modes & slot.Handler.UpdateModes) == 0 )
					continue;
				if ( (Modes & slot.Handler.UpdateBlockModes) != 0 )
					continue;
				if ( slot.State.NextUpdate > now )
					continue;

				// Default 1.0s cadence (matching sithAI_InstinctUpdate pre-set nextUpdate = now + 1000).
				slot.State.NextUpdate = now + 1.0f;
				var oldModes = Modes;
				bool changed = slot.Handler.Execute( this, slot.Entry, slot.State, SithAiEvent.None, emptyData );

				if ( changed && Modes != oldModes )
				{
					EmitEvent( SithAiEvent.ModeChanged, new SithAiEventData { OldModes = oldModes } );
					restarted = true;
					break;
				}
			}

			if ( !restarted )
				break;
		}
	}

	public void LookAtPosition( Vector3 worldPos )
	{
		var delta = (worldPos - _npc.EyePosition).WithZ( 0f );
		if ( delta.LengthSquared <= 1e-4f )
			return;

		_goalLookDir = delta.Normal;
		_hasGoalLookDir = true;
		Modes |= SithAiMode.Turning;
	}

	public void LookInDirection( Vector3 forward )
	{
		var flat = forward.WithZ( 0f );
		if ( flat.LengthSquared <= 1e-4f )
			return;

		_goalLookDir = flat.Normal;
		_hasGoalLookDir = true;
		Modes |= SithAiMode.Turning;
	}

	public float ComputeSpeedUnits( float aiMoveSpeed )
	{
		float steadyJku = _actorTemplate is not null
			? _actorTemplate.SteadySpeedJku( aiMoveSpeed )
			: (0.30f * aiMoveSpeed);
		return Math.Clamp( steadyJku * _unitScale, 45f, 420f );
	}

	/// <summary>Requests movement toward a world destination at a JKDF2 moveSpeed multiplier (0.5..2.5).</summary>
	public bool RequestMoveTo( Vector3 destination, float aiMoveSpeed, GameObject faceTarget = null, float stopDistance = 24f, bool respectLockout = true )
	{
		if ( _actorTemplate?.IsImmobile == true )
			return false;

		if ( respectLockout && Modes.HasFlag( SithAiMode.Moving ) && Time.Now < _moveLockUntil )
			return false;

		float speed = ComputeSpeedUnits( aiMoveSpeed );
		var resolved = destination;
		bool isFlying = _npc.ActiveMovement is FlyingLayer;
		bool navReady = !isFlying && _npc.Scene?.NavMesh?.IsEnabled == true && _npc.Navigation.IsValid();

		if ( navReady )
		{
			var projected = _npc.Scene.NavMesh.GetClosestPoint( destination, 160f );
			if ( projected.HasValue )
				resolved = projected.Value;
		}

		var flatDelta = (resolved - _npc.WorldPosition).WithZ( 0f );
		if ( flatDelta.Length <= MathF.Max( 12f, stopDistance ) )
		{
			StopMovement();
			EmitEvent( SithAiEvent.GoalReached, default );
			return false;
		}

		CurrentMoveDirection = flatDelta.Normal;
		_moveDest = resolved;
		_moveSpeedUnits = speed;
		_moveStopDist = MathF.Max( 16f, stopDistance );
		_faceMoveTarget = faceTarget;
		_lastProgressTime = Time.Now;
		_lastProgressPos = _npc.WorldPosition;

		if ( isFlying && _npc.ActiveMovement is FlyingLayer flyer )
		{
			// FlyingLayer.MoveTo adds Vector3.Up * HoverHeight to target, so anchor resolved.z to the target or ground level
			// to prevent flying droids from ratcheting upward on repeated Follow/Roam ticks!
			if ( faceTarget.IsValid() )
			{
				resolved.z = faceTarget.WorldPosition.z;
			}
			else
			{
				var gTr = _npc.Scene.Trace.Ray( new Vector3( resolved.x, resolved.y, _npc.WorldPosition.z + 120f ), new Vector3( resolved.x, resolved.y, _npc.WorldPosition.z - 600f ) )
					.WithoutTags( "trigger", "noclip", "npc", "player" )
					.IgnoreGameObjectHierarchy( _npc.GameObject )
					.Run();
				if ( gTr.Hit )
					resolved.z = gTr.EndPosition.z;
			}

			_usingFallbackMove = false;
			FallbackVelocity = Vector3.Zero;
			flyer.MoveTo( resolved, _moveStopDist, speed, faceTarget );
		}
		else if ( navReady )
		{
			_usingFallbackMove = false;
			FallbackVelocity = Vector3.Zero;
			_npc.Navigation.MoveTo( resolved, _moveStopDist, speed, faceTarget );
		}
		else
		{
			_usingFallbackMove = true;
		}

		if ( faceTarget.IsValid() )
			LookAtPosition( GetTargetAimPoint( faceTarget ) );
		else
			LookAtPosition( resolved );

		Modes |= SithAiMode.Moving;
		return true;
	}

	public void LockMovementFor( float seconds )
	{
		_moveLockUntil = MathF.Max( _moveLockUntil, Time.Now + seconds );
	}

	/// <summary>Queues a jump velocity either waiting for .KEY marker 11/12 (icjumpa.key) or launching immediately.</summary>
	public void QueueJump( Vector3 launchVelocity, bool waitForJumpMarker )
	{
		if ( !waitForJumpMarker )
		{
			_hasPendingJump = false;
			_npc.Launch( launchVelocity );
			return;
		}

		_hasPendingJump = true;
		_pendingJumpVel = launchVelocity;
	}

	public void ExecutePendingJump( float velScale = 1f )
	{
		if ( !_hasPendingJump )
			return;

		_hasPendingJump = false;
		var v = _pendingJumpVel;
		if ( velScale > 1.1f )
			v *= MathF.Min( velScale, 1.5f );
		_npc.Launch( v );
	}

	public void CancelPendingJump() => _hasPendingJump = false;

	/// <summary>Probes across a gap along moveDir (OpenJKDF2 sithAICmd_Jump HITCLIFF).</summary>
	public bool ProbeJumpGap( float maxGapJku, out Vector3 landingPos )
	{
		landingPos = default;
		float gapUnits = Math.Clamp( maxGapJku * _unitScale, 60f, 260f );
		var dir = CurrentMoveDirection.WithZ( 0f );
		if ( dir.LengthSquared < 1e-4f )
			dir = _npc.WorldRotation.Forward.WithZ( 0f );
		if ( dir.LengthSquared < 1e-4f )
			return false;
		dir = dir.Normal;

		foreach ( float frac in new[] { 1.0f, 0.7f } )
		{
			var probe = _npc.WorldPosition + dir * (gapUnits * frac);
			var tr = _npc.Scene.Trace.Ray( probe + Vector3.Up * 48f, probe + Vector3.Down * 120f )
				.WithoutTags( "trigger", "noclip", "npc", "player" )
				.IgnoreGameObjectHierarchy( _npc.GameObject )
				.Run();

			if ( tr.Hit && tr.Normal.z >= 0.65f )
			{
				landingPos = tr.EndPosition;
				return true;
			}
		}

		return false;
	}

	/// <summary>Probes for a climbable ledge ahead up to maxUpJku (OpenJKDF2 sithAICmd_Jump HITWALL/TOUCHED).</summary>
	public bool ProbeJumpUp( float maxUpJku, out Vector3 landingPos )
	{
		landingPos = default;
		float maxUp = Math.Clamp( maxUpJku * _unitScale, 36f, 180f );
		var dir = CurrentMoveDirection.WithZ( 0f );
		if ( dir.LengthSquared < 1e-4f )
			dir = _npc.WorldRotation.Forward.WithZ( 0f );
		if ( dir.LengthSquared < 1e-4f )
			return false;
		dir = dir.Normal;

		// Check headroom above actor first.
		var headStart = _npc.WorldPosition + Vector3.Up * 40f;
		if ( _npc.Scene.Trace.Ray( headStart, headStart + Vector3.Up * maxUp )
			.WithoutTags( "trigger", "noclip", "npc", "player" )
			.IgnoreGameObjectHierarchy( _npc.GameObject )
			.Run().Hit )
		{
			return false;
		}

		var topProbe = _npc.WorldPosition + Vector3.Up * (maxUp + 24f) + dir * (_npc.AgentRadius + 38f);
		var downTr = _npc.Scene.Trace.Ray( topProbe, topProbe + Vector3.Down * (maxUp + 20f) )
			.WithoutTags( "trigger", "noclip", "npc", "player" )
			.IgnoreGameObjectHierarchy( _npc.GameObject )
			.Run();

		if ( !downTr.Hit || downTr.Normal.z < 0.65f )
			return false;

		float deltaZ = downTr.EndPosition.z - _npc.WorldPosition.z;
		if ( deltaZ < 18f || deltaZ > maxUp + 12f )
			return false;

		landingPos = downTr.EndPosition;
		return true;
	}

	public void StopMovement()
	{
		Modes &= ~SithAiMode.Moving;
		_usingFallbackMove = false;
		_faceMoveTarget = null;
		FallbackVelocity = Vector3.Zero;

		if ( _npc.ActiveMovement.IsValid() )
			_npc.ActiveMovement.Stop();
	}

	/// <summary>Updates cached sight status to CombatTarget (evaluated at most once per tick).</summary>
	public SithSightStatus EvaluateTargetSight( float? maxDistJkuOverride = null, bool applyStealth = false )
	{
		if ( !IsLiveHostile( CombatTarget ) )
		{
			LastTargetSightStatus = SithSightStatus.Occluded;
			return LastTargetSightStatus;
		}

		float now = Time.Now;
		if ( now - _lastTargetSightTime < 0.02f && !maxDistJkuOverride.HasValue )
			return LastTargetSightStatus;

		bool wasVisible = LastTargetSightStatus == SithSightStatus.Visible;
		float maxDistJku = maxDistJkuOverride ?? _npc.EffectiveSightRange / _unitScale;
		LastTargetSightStatus = CheckSight( CombatTarget, maxDistJku, applyStealth && !wasVisible, out float distJku );
		LastTargetDistanceJku = distJku;
		_lastTargetSightTime = now;

		if ( LastTargetSightStatus == SithSightStatus.Visible )
		{
			TargetLastKnownPos = GetTargetAimPoint( CombatTarget );
			TargetLastSeenTime = Time.Now;
		}

		return LastTargetSightStatus;
	}

	/// <summary>Updates cached sight status to MoveTarget (evaluated at most once per tick).</summary>
	public SithSightStatus EvaluateMoveSight()
	{
		if ( !IsLiveTarget( MoveTarget ) )
		{
			LastMoveSightStatus = SithSightStatus.Occluded;
			return LastMoveSightStatus;
		}

		float now = Time.Now;
		if ( now - _lastMoveSightTime < 0.02f )
			return LastMoveSightStatus;

		float maxDistJku = _npc.EffectiveSightRange / _unitScale;
		LastMoveSightStatus = CheckSight( MoveTarget, maxDistJku, applyStealth: false, out float distJku );
		LastMoveDistanceJku = distJku;
		_lastMoveSightTime = now;

		if ( LastMoveSightStatus == SithSightStatus.Visible )
		{
			MoveLastKnownPos = MoveTarget.WorldPosition;
			MoveLastSeenTime = Time.Now;
		}

		return LastMoveSightStatus;
	}

	/// <summary>
	/// Mirrors OpenJKDF2 sithAI_CheckSightThing + sithAI_CanDetectSightThing.
	/// </summary>
	public SithSightStatus CheckSight( GameObject target, float maxDistJku, bool applyStealth, out float distJku )
	{
		distJku = float.MaxValue;
		if ( !target.IsValid() || target.IsDestroyed )
			return SithSightStatus.Occluded;

		var eye = _npc.EyePosition;
		var aimPt = GetTargetAimPoint( target );
		var delta = aimPt - eye;
		float distUnits = delta.Length;
		distJku = distUnits / _unitScale;

		float maxDistUnits = maxDistJku * _unitScale;
		if ( distUnits > maxDistUnits )
			return SithSightStatus.TooFar;

		// Horizontal FOV check (matching sithAI_CheckSightThing, bypassing inside 64u personal space).
		if ( distUnits > 64f && AiClass is not null )
		{
			float fovCos = AiClass.FovCos;
			if ( fovCos > -0.999f )
			{
				var flatDir = delta.WithZ( 0f );
				if ( flatDir.LengthSquared > 1e-4f )
				{
					flatDir = flatDir.Normal;
					float fwd = Vector3.Dot( _npc.WorldRotation.Forward.WithZ( 0f ).Normal, flatDir );
					if ( fwd < fovCos )
						return SithSightStatus.OutOfFov;
				}
			}
		}

		// Line-of-sight trace.
		if ( !HasLineOfSightToTarget( eye, aimPt, target ) )
			return SithSightStatus.Occluded;

		// Probabilistic stealth/visibility check when transitioning unseen -> seen at dist >= 2.0 JKU.
		if ( applyStealth && distJku >= 2.0f )
		{
			float awareness = 1.0f;
			if ( !Modes.HasFlag( SithAiMode.Active ) )
				awareness *= 0.5f;

			bool glowingSaber = HasIgnitedLightsaber( target );
			if ( !glowingSaber )
			{
				awareness *= 1.0f - Math.Clamp( (distJku - 2.0f) * 0.1f, 0f, 0.6f );

				if ( target.Components.Get<PlayerController>() is { IsValid: true } pc )
				{
					if ( pc.IsDucking )
						awareness *= 0.75f;
					if ( pc.Velocity.LengthSquared < 144f )
						awareness *= 0.5f;
				}
			}

			awareness = Math.Clamp( awareness, 0.05f, 1.0f );
			if ( Game.Random.Float( 0f, 1f ) >= awareness )
				return SithSightStatus.Occluded;
		}

		return SithSightStatus.Visible;
	}

	public bool HasLineOfSightToPoint( Vector3 from, Vector3 to, GameObject ignoreExtra = null )
	{
		var tr = _npc.Scene.Trace.Ray( from, to )
			.WithoutTags( "trigger", "noclip" )
			.IgnoreGameObjectHierarchy( _npc.GameObject );

		if ( ignoreExtra.IsValid() )
			tr = tr.IgnoreGameObjectHierarchy( ignoreExtra );

		return !tr.Run().Hit;
	}

	public bool HasLineOfSightToTarget( Vector3 from, Vector3 to, GameObject target )
	{
		var tr = _npc.Scene.Trace.Ray( from, to )
			.WithoutTags( "trigger", "noclip" )
			.IgnoreGameObjectHierarchy( _npc.GameObject )
			.Run();

		if ( !tr.Hit )
			return true;

		return tr.GameObject.IsValid() &&
			(tr.GameObject == target || target.IsDescendant( tr.GameObject ) || tr.GameObject.IsDescendant( target ));
	}

	/// <summary>Finds nearest live player (or hostile NPC) regardless of faction — used by SenseDanger fleeOnSight (Mouse Droid).</summary>
	public GameObject FindNearestPlayerOrHostile()
	{
		var hostile = FindBestHostileTarget();
		if ( hostile.IsValid() )
			return hostile;

		if ( NpcConVars.NoTarget )
			return null;

		GameObject best = null;
		float bestDistSq = _npc.EffectiveSightRange * _npc.EffectiveSightRange;
		var eye = _npc.EyePosition;
		foreach ( var pc in _npc.Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.IsValid() || !IsLiveTarget( pc.GameObject ) )
				continue;

			float dSq = eye.DistanceSquared( pc.WorldPosition );
			if ( dSq < bestDistSq )
			{
				bestDistSq = dSq;
				best = pc.GameObject;
			}
		}

		return best;
	}

	/// <summary>Finds the best live hostile target (player or hostile NPC) within sight distance.</summary>
	public GameObject FindBestHostileTarget()
	{
		// 1. Prefer SensesLayer visible hostiles when available.
		if ( _npc.Senses.IsValid() )
		{
			var sensed = _npc.Senses.FindBestTarget() ?? _npc.Senses.FindNearestVisible( Disposition.Hostile );
			if ( IsLiveHostile( sensed ) )
				return sensed;
		}

		// 2. Supplement with direct scan across players & NPCs (covers custom EffectiveSightRange / FOV / Sandbox skirmishes).
		GameObject best = null;
		float bestDistSq = _npc.EffectiveSightRange * _npc.EffectiveSightRange;
		var eye = _npc.EyePosition;

		if ( !NpcConVars.NoTarget )
		{
			foreach ( var pc in _npc.Scene.GetAllComponents<PlayerController>() )
			{
				if ( !pc.IsValid() || !IsLiveHostile( pc.GameObject ) )
					continue;

				float dSq = eye.DistanceSquared( pc.WorldPosition );
				if ( dSq < bestDistSq )
				{
					bestDistSq = dSq;
					best = pc.GameObject;
				}
			}
		}

		foreach ( var other in _npc.Scene.GetAllComponents<BaseNpc>() )
		{
			if ( !other.IsValid() || other == _npc || other.Health < 1f || !IsLiveHostile( other.GameObject ) )
				continue;

			float dSq = eye.DistanceSquared( other.WorldPosition );
			if ( dSq < bestDistSq )
			{
				bestDistSq = dSq;
				best = other.GameObject;
			}
		}

		return best;
	}

	public bool IsLiveTarget( GameObject go )
	{
		if ( !go.IsValid() || go.IsDestroyed )
			return false;

		if ( go.Components.GetInAncestorsOrSelf<BaseNpc>() is { IsValid: true } npc )
			return npc.Health >= 1f;

		if ( go.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } )
		{
			if ( NpcConVars.NoTarget )
				return false;
			if ( go.Components.GetInChildrenOrSelf<Component.IDamageable>() is Component comp )
				return comp.Active && ((Component.IDamageable)comp).Health >= 1f;
			return true;
		}

		return false;
	}

	public bool IsLiveHostile( GameObject go )
	{
		if ( !IsLiveTarget( go ) )
			return false;

		return _npc.GetRelationship( go ).Disposition == Disposition.Hostile;
	}

	public bool CanWalkAt( Vector3 probePos )
	{
		if ( Modes.HasFlag( SithAiMode.NoCheckForCliff ) || _actorTemplate?.IsFlying == true )
			return true;

		float maxDrop = MathF.Max( 24f, (AiClass?.MaxStep ?? 0.2f) * _unitScale );
		float startZ = probePos.z + 28f;
		var start = new Vector3( probePos.x, probePos.y, startZ );
		var end = new Vector3( probePos.x, probePos.y, probePos.z - maxDrop );

		var tr = _npc.Scene.Trace.Ray( start, end )
			.WithoutTags( "trigger", "noclip", "npc", "player" )
			.IgnoreGameObjectHierarchy( _npc.GameObject )
			.Run();

		return tr.Hit && tr.Normal.z >= 0.65f;
	}

	public static Vector3 GetTargetAimPoint( GameObject target )
	{
		if ( !target.IsValid() )
			return Vector3.Zero;

		if ( target.Components.GetInAncestorsOrSelf<BaseNpc>() is { IsValid: true } npc )
			return npc.WorldPosition + Vector3.Up * (npc.EyeHeight * 0.72f);

		if ( target.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } pc )
			return pc.WorldPosition + Vector3.Up * (pc.IsDucking ? 26f : 40f);

		return target.WorldPosition + Vector3.Up * 36f;
	}

	public static Vector3 GetTargetVelocity( GameObject target )
	{
		if ( !target.IsValid() )
			return Vector3.Zero;

		if ( target.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } pc )
			return pc.Velocity;

		if ( target.Components.GetInAncestorsOrSelf<BaseNpc>() is { IsValid: true } npc )
			return npc.Animation.IsValid() ? npc.Animation.MoveVelocity : Vector3.Zero;

		if ( target.Components.GetInAncestorsOrSelf<Rigidbody>() is { IsValid: true } rb )
			return rb.Velocity;

		return Vector3.Zero;
	}

	private static bool HasIgnitedLightsaber( GameObject target )
	{
		var saber = target.Components.GetInDescendantsOrSelf<SithLightsaber>();
		return saber.IsValid() && saber.IsActive && saber.IsIgnited;
	}

	private void TryWakeFromPlayerSight()
	{
		if ( NpcConVars.NoTarget )
			return;

		var myPos = _npc.EyePosition;
		foreach ( var pc in _npc.Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.IsValid() )
				continue;

			var toMe = myPos - pc.EyePosition;
			float dist = toMe.Length;
			if ( dist > 2600f )
				continue;

			if ( dist < 160f || (Vector3.Dot( pc.EyeAngles.Forward, toMe / MathF.Max( 1f, dist ) ) > 0.35f &&
				HasLineOfSightToTarget( pc.EyePosition, myPos, pc.GameObject )) )
			{
				WakeFromSleep();
				return;
			}
		}
	}

	private void UpdateTurning( float dt )
	{
		if ( dt <= 1e-5f || _actorTemplate?.IsImmobile == true || _npc.Puppet?.HasTurretJoints == true )
			return;

		// Keep facing move faceTarget (or combat target while attacking and not fleeing).
		if ( _faceMoveTarget.IsValid() && !_faceMoveTarget.IsDestroyed )
		{
			var toFace = (_faceMoveTarget.WorldPosition - _npc.WorldPosition).WithZ( 0f );
			if ( toFace.LengthSquared > 1e-4f )
			{
				_goalLookDir = toFace.Normal;
				_hasGoalLookDir = true;
			}
		}

		if ( _hasGoalLookDir )
		{
			float currentYaw = _npc.WorldRotation.Yaw();
			float targetYaw = Rotation.LookAt( _goalLookDir, Vector3.Up ).Yaw();
			float diff = NormalizeAngle( targetYaw - currentYaw );
			float turnSpeedDeg = Math.Clamp( _actorTemplate?.MaxRotVel ?? 200f, 90f, 360f );
			float maxStep = turnSpeedDeg * dt;

			if ( MathF.Abs( diff ) <= MathF.Max( 2.5f, maxStep ) )
			{
				_npc.WorldRotation = Rotation.FromYaw( targetYaw );
				Modes &= ~SithAiMode.Turning;
				TurnSign = 0f;
			}
			else
			{
				float step = MathF.Sign( diff ) * maxStep;
				_npc.WorldRotation = Rotation.FromYaw( currentYaw + step );
				Modes |= SithAiMode.Turning;
				TurnSign = MathF.Sign( diff );
			}
		}

		float nowYaw = _npc.WorldRotation.Yaw();
		YawRateDegreesPerSec = NormalizeAngle( nowYaw - _prevYaw ) / dt;
		_prevYaw = nowYaw;
	}

	private void UpdateAimPitch()
	{
		if ( _actorTemplate?.CanRotateHead == false )
		{
			_npc.Puppet.SetAimPitchTarget( 0f );
			return;
		}

		if ( Modes.HasFlag( SithAiMode.Active ) && Modes.HasFlag( SithAiMode.TargetVisible ) && IsLiveTarget( CombatTarget ) )
		{
			var delta = GetTargetAimPoint( CombatTarget ) - _npc.EyePosition;
			float horiz = delta.WithZ( 0f ).Length;
			if ( horiz > 8f )
			{
				float pitchDeg = MathF.Atan2( delta.z, horiz ) * (180f / MathF.PI);
				_npc.Puppet.SetAimPitchTarget( pitchDeg );
				return;
			}
		}

		_npc.Puppet.SetAimPitchTarget( 0f );
	}

	private void UpdateMovementMonitoring( float dt )
	{
		if ( !Modes.HasFlag( SithAiMode.Moving ) )
			return;

		var toDest = (_moveDest - _npc.WorldPosition).WithZ( 0f );
		float dist = toDest.Length;
		if ( dist > 1e-3f )
			CurrentMoveDirection = toDest / dist;

		if ( dist <= _moveStopDist )
		{
			StopMovement();
			EmitEvent( SithAiEvent.GoalReached, default );
			return;
		}

		// Cliff probe ahead of movement vector.
		var ahead = _npc.WorldPosition + CurrentMoveDirection * MathF.Max( 28f, _npc.AgentRadius + 14f );
		if ( !CanWalkAt( ahead ) )
		{
			StopMovement();
			EmitEvent( SithAiEvent.HitCliff, default );
			return;
		}

		if ( _usingFallbackMove )
		{
			var step = CurrentMoveDirection * (_moveSpeedUnits * dt);
			var probeFrom = _npc.WorldPosition + Vector3.Up * 30f;
			var wallTr = _npc.Scene.Trace.Ray( probeFrom, probeFrom + CurrentMoveDirection * (_npc.AgentRadius + 16f) )
				.WithoutTags( "trigger", "noclip" )
				.IgnoreGameObjectHierarchy( _npc.GameObject )
				.Run();

			if ( wallTr.Hit )
			{
				StopMovement();
				EmitEvent( SithAiEvent.HitWall, default );
				return;
			}

			_npc.WorldPosition += step;
			FallbackVelocity = CurrentMoveDirection * _moveSpeedUnits;
			return;
		}

		if ( _npc.ActiveMovement.IsValid() )
		{
			if ( _npc.ActiveMovement.Status == MovementLayer.MovementStatus.Arrived )
			{
				StopMovement();
				EmitEvent( SithAiEvent.GoalReached, default );
				return;
			}

			if ( _npc.ActiveMovement.Status == MovementLayer.MovementStatus.Failed )
			{
				StopMovement();
				EmitEvent( SithAiEvent.HitWall, default );
				return;
			}
		}

		// Stuck detector: if almost zero progress over 1.25s, raise HitWall so Follow/Flee can steer around.
		if ( _npc.WorldPosition.Distance( _lastProgressPos ) > 14f )
		{
			_lastProgressPos = _npc.WorldPosition;
			_lastProgressTime = Time.Now;
		}
		else if ( Time.Now - _lastProgressTime > 1.25f )
		{
			StopMovement();
			EmitEvent( SithAiEvent.HitWall, default );
		}
	}

	private static float NormalizeAngle( float deg )
	{
		deg %= 360f;
		if ( deg > 180f ) deg -= 360f;
		if ( deg < -180f ) deg += 360f;
		return deg;
	}
}
