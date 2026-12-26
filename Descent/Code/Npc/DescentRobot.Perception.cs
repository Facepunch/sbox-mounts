using Sandbox.Npcs;
using System;

namespace Descent;

// Port of descent_perception.lua, plus the parts of VJBase's enemy tracking the addon sat on top of:
// the candidate list (RelationshipEnts), GetEnemy/ForceSetEnemy/ResetEnemy and the enemy-forget timeout.
public sealed partial class DescentRobot
{
	/// <summary>Descent_state_table: Lua indexes [awareness][current+1][goal+1]. Only awareness is one-based.</summary>
	static readonly int[][][] Transitions =
	[
		[ [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,1,3,3,3,5,6], [1,5,5,5,4,5,6], [1,3,3,3,4,5,5] ],
		[ [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,3,4,4], [1,1,3,3,3,5,6], [1,3,3,3,4,5,5] ],
		[ [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,3,3,3,4,5,6], [1,4,4,4,3,4,4], [1,1,3,3,3,5,6], [1,3,3,3,4,5,5] ],
		[ [1,4,4,4,4,4,4], [1,4,4,4,4,4,4], [1,4,4,4,4,4,4], [1,4,4,4,4,4,4], [1,4,4,4,4,4,4], [1,4,4,4,4,4,4], [1,4,4,4,4,4,4] ],
	];

	static int NextGoal( int awareness, int current, int goal ) => Transitions[awareness - 1][current][goal];

	const float AlertRadius = 80 * 10;

	// Targets and memory.
	internal GameObject Enemy { get; private set; }
	GameObject _huntTarget, _heardTarget, _alertTarget, _hitTarget, _lastSeenEnemy, _voiceTarget;
	Vector3? _heardPosition, _alertPosition, _hitPosition, _lastSeenPosition;
	float _heardAt, _heardUntil, _alertUntil, _hitTargetUntil, _pursuitUntil, _lastVisibleTime, _nextIntruderReport;

	/// <summary>DESCENT_OVERALL_AGITATION, shared by every robot.</summary>
	float OverallAgitation { get => Shared.Agitation; set => Shared.Agitation = value; }

	int _awareness;
	float _awarenessTime;
	internal int _aiState = 1, _aiGoal = 2, _previousVisibility;
	int _multiAgitation;
	internal int Visibility_ { get; private set; }
	string _animationReaction;
	float _voiceLastSeen = float.NegativeInfinity, _voiceLastAttack = float.NegativeInfinity, _voiceNextMisc;

	readonly Dictionary<GameObject, (float NextTime, int Visibility, float UpdatedAt)> _sightChecks = [];

	// VJ creature base MaintainRelationships runs independently of OnThinkActive
	// (including during morph). Only remove per-entity relations installed here.
	readonly HashSet<BaseNpc> _perceivedBy = new();
	const float LookDistance = 6500;

	void ReleaseRelationships()
	{
		foreach ( var npc in _perceivedBy )
			if ( npc.IsValid() && npc.GetRelationship( GameObject ) is { Disposition: Disposition.Hostile, Priority: 0 } )
				npc.ClearRelationship( GameObject );
		_perceivedBy.Clear();
		_candidates = [];
		_nextCandidateScan = 0;
	}

	(GameObject Actor, int RobotType)[] _candidates = [];
	float _nextCandidateScan;

	// Friendly line-of-sight blocker (set by Visibility, read by crowd escape and the fire check).
	GameObject _friendlySightBlocker, _friendlySightEnemy;
	float _friendlySightUntil;

	// Relationships and cloak memory belong to the occupant. The seat's hull intercepts traces.
	internal static GameObject Actor( GameObject body ) =>
		body.GetComponentInParent<PyroGX>()?.GetOccupant()?.GameObject ?? body;
	internal static GameObject Body( GameObject actor ) =>
		actor.GetComponentInParent<PyroGX>() is { } ship && ship.GetOccupant()?.GameObject == actor ? ship.GameObject : actor;
	internal static Vector3 AimCenter( GameObject actor )
	{
		if ( actor.GetComponent<DescentRobot>() is { } robot ) return robot.Center;
		var body = Body( actor );
		return body.GetComponent<PyroGX>() is not null ? body.WorldPosition : body.GetBounds().Center;
	}

	// BaseNpc.IsLiveTarget only tests whether a damage component is active.
	// Lua rejects dead actors even before their component is disabled.
	static bool LivingActor( GameObject actor )
	{
		if ( !actor.IsValid() ) return false;
		if ( actor.GetComponent<BaseNpc>() is { } npc ) return npc.Active && npc.Health > 0;
		return actor.GetComponent<PlayerController>() is not null &&
			actor.GetComponent<IDamageable>() is { Health: > 0 } and Component { Active: true };
	}

	/// <summary>Descent_ValidTarget.</summary>
	internal bool ValidTarget( GameObject ent )
		=> ent.IsValid() && ent != GameObject && GetDisposition( ent ) == Disposition.Hostile
			&& LivingActor( ent ) && !ent.Tags.Has( "notarget" );

	internal bool CanReceiveBlast( GameObject target )
	{
		if ( !target.IsValid() ) return false;
		if ( target.GetComponent<PlayerController>() is not null )
			return LivingActor( target ) && !target.Tags.Has( "notarget" );
		return target.GetComponent<BaseNpc>() is not { } npc ||
			(npc.Health > 0 && GetDisposition( target ) != Disposition.Friendly);
	}

	internal bool IsFriendlyRobot( DescentRobot other )
		=> other is not null && other != this && !other.Dead && GetDisposition( other.GameObject ) == Disposition.Friendly;

	void RefreshCandidates()
	{
		if ( Time.Now < _nextCandidateScan ) return;
		_nextCandidateScan = Time.Now + 1;
		_perceivedBy.RemoveWhere( static npc => !npc.IsValid() );
		var state = Shared;
		state.IndexActors();
		// Dictionary.Remove preserves the active enumerator on this runtime.
		foreach ( var entry in _sightChecks )
			if ( !ValidTarget( entry.Key ) ) _sightChecks.Remove( entry.Key );
		_candidates = state.ScanCandidates( this );
	}

	internal void MaintainRelationship( BaseNpc npc )
	{
		if ( !ValidTarget( npc.GameObject ) ||
			WorldPosition.DistanceSquared( npc.WorldPosition ) > LookDistance * LookDistance ) return;
		if ( npc.GetRelationship( GameObject ) is not { Disposition: Disposition.Neutral, Priority: 0 } ) return;
		npc.SetRelationship( GameObject, Disposition.Hostile, 0 );
		_perceivedBy.Add( npc );
	}

	/// <summary>ent:Visible(enemy) then GetAimPosition (the aim point on a live actor), else the object's centre.</summary>
	internal Vector3 TargetPosition( GameObject enemy )
		=> ResolveTarget( enemy, enemy.GetComponent<DescentRobot>(), SightLine() );

	Vector3 ResolveTarget( GameObject enemy, DescentRobot robot, in SceneTrace line )
	{
		if ( DescentCloak.GetBelief( this, enemy ) is { } belief ) return belief;
		// WorldSpaceCenter uses the rotated collision hull. Render parts and
		// child attachments must not shift the hidden target or the sight ray.
		if ( robot is not null )
		{
			if ( robot.GetCloakBelief( EntIndex ) is { } robotBelief ) return robotBelief;
			var point = robot.Center;
			return robot.Active && ClearRay( enemy, point, line ) ? CalculateAimPoint( enemy ) : point;
		}
		var body = Body( enemy );
		if ( body != enemy ) return body.WorldPosition;
		var center = enemy.GetBounds().Center;
		if ( IsLiveTarget( enemy ) && ClearRay( enemy, enemy.GetComponent<PyroGX>() is null ? center : enemy.WorldPosition, line ) )
			return CalculateAimPoint( enemy );
		return center;
	}

	/// <summary>ent:Visible(other): an unobstructed ray from our centre.</summary>
	bool CanSee( GameObject other )
	{
		other = Body( other );
		return ClearRay( other, AimCenter( other ), SightLine() );
	}

	SceneTrace SightLine() => Scene.Trace.IgnoreGameObjectHierarchy( GameObject ).WithoutTriggers();

	bool ClearRay( GameObject other, Vector3 point, in SceneTrace line )
	{
		var trace = line.Ray( Center, point ).Run();
		return !trace.Hit || trace.GameObject == other || (trace.GameObject.IsValid() && other.IsDescendant( trace.GameObject ));
	}

	/// <summary>Descent_GetViewThreshold.</summary>
	float ViewThreshold => Profile.fieldOfView - OverallAgitation / 128;

	/// <summary>
	/// Descent_Visibility: 0 not visible, 1 visible outside the view cone, 2 visible inside it.
	/// Also returns the trace (used for the homing-clearance check).
	/// </summary>
	internal (int, SceneTraceResult) Visibility( GameObject enemy, Vector3? originOverride = null )
	{
		if ( !enemy.IsValid() ) return (0, default);
		return TraceVisibility( enemy, originOverride ?? Center, TargetPosition( enemy ), SightLine().Size( SightHull ) );
	}

	static readonly BBox SightHull = new( new Vector3( -UnitScale / 4 ), new Vector3( UnitScale / 4 ) );

	(int, SceneTraceResult) TraceVisibility( GameObject enemy, Vector3 origin, Vector3 position, in SceneTrace sight )
	{
		// func_breakable_surf (glass) is looked through, up to eight panes.
		SceneTraceResult trace = default;
		var builder = sight.FromTo( origin, position );
		for ( int i = 0; i < 8; i++ )
		{
			trace = builder.Run();
			if ( !trace.Hit || !trace.GameObject.IsValid() || !DescentShot.IsPane( trace.GameObject ) ) break;
			builder = builder.IgnoreGameObjectHierarchy( trace.GameObject );
		}

		bool clear = !trace.Hit;
		if ( trace.Hit )
		{
			var body = Body( enemy );
			clear = trace.GameObject == body || (trace.GameObject.IsValid() && body.IsDescendant( trace.GameObject ));
		}
		if ( enemy == Enemy )
		{
			// A collider can outlive its hierarchy during disconnect. As in
			// Descent_Visibility, the hit still obstructs sight, but only a
			// valid robot can be remembered as a friendly blocker.
			var root = !clear && trace.GameObject.IsValid() ? trace.GameObject.Root : null;
			var blocker = root.IsValid() ? root.GetComponent<DescentRobot>() : null;
			if ( blocker.IsValid() && IsFriendlyRobot( blocker ) )
			{
				_friendlySightBlocker = blocker.GameObject;
				_friendlySightEnemy = enemy;
				_friendlySightUntil = Time.Now + 0.35f;
			}
			else _friendlySightBlocker = null;
		}
		if ( !clear ) return (0, trace);
		float dot = Forward.Dot( QuickDirection( position - origin ) );
		return (dot > ViewThreshold ? 2 : 1, trace);
	}

	// ----- Voice (Descent_UpdateRobotVoice) -----

	void UpdateRobotVoice( int visibility, int previousVisibility, float now )
	{
		if ( visibility != 2 ) return;
		if ( previousVisibility != 2 )
		{
			if ( previousVisibility == 0 )
			{
				if ( _voiceLastSeen + 0.5f < now )
				{
					DescentEffects.PlayGameSound( Info.SeeSound, Center );
					_voiceLastAttack = now;
					_voiceNextMisc = now + 1 + Game.Random.Float( 0, 0.5f ) * 4;
				}
			}
			else if ( _voiceLastAttack + 0.25f < now )
			{
				DescentEffects.PlayGameSound( Info.AttackSound, Center );
				_voiceLastAttack = now;
			}
		}
		if ( now > _voiceNextMisc )
		{
			_voiceNextMisc = now + Game.Random.Float( 1, 1.5f ) * (7 - Difficulty) / 2;
			DescentEffects.PlayGameSound( Info.AttackSound, Center );
		}
	}

	// ----- Awareness -----

	/// <summary>Descent_RecoverSourceFlinch.</summary>
	void RecoverSourceFlinch( bool bossPhase )
	{
		if ( bossPhase )
		{
			if ( !IsBoss ) return;
			if ( _aiState == 4 ) _aiState = 5;
			if ( _aiGoal == 4 ) _aiGoal = 5;
			if ( _animationReaction == "flinch" ) _animationReaction = null;
		}
		else if ( _aiGoal == 4 && Time.Now > _nextFire ) _aiGoal = 5;
	}

	void RaiseAwareness( int level )
	{
		if ( level > _awareness )
		{
			_awareness = level;
			_awarenessTime = 3;
		}
	}

	/// <summary>Descent_UpdateAwarenessState.</summary>
	void UpdateAwarenessState( int visibility )
	{
		int current = _aiState, goal = _aiGoal;
		var target = Enemy;
		if ( ValidTarget( target ) &&
			((_huntTarget == target && Time.Now < _pursuitUntil) || (_heardTarget == target && Time.Now < _heardUntil)) )
		{
			RaiseAwareness( 1 );
			if ( _awareness == 1 ) _awarenessTime = MathF.Max( _awarenessTime, 3 );
			if ( goal <= 2 ) goal = 3;
		}
		if ( _awareness == 0 ) goal = 1;
		if ( current == 4 && goal == 4 ) goal = 3;
		if ( visibility == 2 )
		{
			if ( _previousVisibility != 2 && (current == 1 || goal == 1) ) { current = 5; goal = 5; }
			if ( _awareness == 0 ) _awareness = 3;
		}
		// A robot with no animation profile or no guns skips the intermediate states.
		if ( Info.GunCount == 0 || !HasAnimationProfile ) current = goal;
		int awareness = _awareness;
		if ( awareness > 0 )
		{
			goal = NextGoal( awareness, current, goal );
			if ( awareness == 4 ) { _awareness = 3; _awarenessTime = 3; }
		}
		target = Enemy;
		if ( visibility >= 1 && ValidTarget( target ) && _animationReaction != "flinch" && goal <= 3 )
		{
			var direction = QuickDirection( TargetPosition( target ) - Center );
			if ( Forward.Dot( direction ) >= 7f / 8 )
			{
				goal = 5;
				if ( awareness <= 1 ) { _awareness = 1; _awarenessTime = 3; }
			}
			else if ( goal <= 2 && Forward.Dot( direction ) >= 1f / 2 ) goal = 3;
		}
		if ( current == 1 && goal == 1 && visibility > 0 && Time.Now >= _nextFire ) goal = 5;
		if ( goal == 5 && Time.Now > _nextFire ) current = 5;
		_aiState = current;
		_aiGoal = goal;
		_previousVisibility = visibility;
	}

	// ----- Awareness events -----

	void ReceiveAwarenessEvent( int level, Vector3 position, GameObject target )
	{
		if ( !ValidTarget( target ) ) return;
		RaiseAwareness( level );
		_alertTarget = target;
		_alertPosition = position;
		_alertUntil = Time.Now + 3;
		if ( !ValidTarget( Enemy ) ) Enemy = target;
	}

	internal void HearGunfire( GameObject target, Vector3 position )
	{
		ReceiveAwarenessEvent( 1, position, target );
		_heardTarget = target;
		_heardPosition = position;
		_heardAt = Time.Now;
		_heardUntil = Time.Now + HuntMemory;
	}

	/// <summary>Descent_NotifySleepingAllies.</summary>
	void NotifySleepingAllies( GameObject target, Vector3 position )
	{
		float now = Time.Now;
		if ( now < _nextIntruderReport || !ValidTarget( target ) ) return;
		_nextIntruderReport = now + 1;
		foreach ( var robot in Scene.GetAllComponents<DescentRobot>() )
		{
			if ( robot == this || robot.Dead || robot.Health <= 0 ) continue;
			if ( robot._aiState != 1 || robot._awareness != 0 ) continue;
			if ( Vector3.DistanceBetween( WorldPosition, robot.WorldPosition ) > AlertRadius ) continue;
			if ( !IsFriendlyRobot( robot ) || !robot.ValidTarget( target ) ) continue;
			robot.HearGunfire( target, position );
			robot.Enemy = target;
		}
	}

	/// <summary>Descent_ShouldTransferTarget.</summary>
	bool ShouldTransferTarget( GameObject attacker, GameObject current, Random random )
	{
		if ( !ValidTarget( current ) || current == attacker ) return true;
		if ( _multiAgitation < 70 ) return true;
		var (ownerIndex, attackerIndex, count) = TargetRanks( attacker, current );
		if ( ownerIndex < 0 || attackerIndex < 0 ) return true;
		return TransferRoll( EntIndex, ownerIndex, attackerIndex, count, random );
	}

	static bool TransferRoll( int robot, int owner, int attacker, int count, System.Random random )
		=> (robot % 4 + attacker) % count > (robot % 4 + owner) % count || random.Int( 0, 32767 ) > 0x4400;

	// Rank the pair directly rather than allocating and sorting the roster for every hit.
	(int Current, int Attacker, int Count) TargetRanks( GameObject attacker, GameObject current )
	{
		var state = Shared;
		bool players = attacker.GetComponent<PlayerController>() != null && current.GetComponent<PlayerController>() != null;
		int ownerIndex = 0, attackerIndex = 0, count = 0;
		bool foundCurrent = false, foundAttacker = false;

		bool Before( GameObject a, GameObject b )
		{
			if ( players )
			{
				var left = a.Network.Owner?.ConnectionTime;
				var right = b.Network.Owner?.ConnectionTime;
				if ( left != right ) return Nullable.Compare( left, right ) < 0;
			}
			return state.ActorIndex( a ) < state.ActorIndex( b );
		}

		void Include( GameObject actor )
		{
			if ( actor == current ) foundCurrent = true;
			else if ( Before( actor, current ) ) ownerIndex++;
			if ( actor == attacker ) foundAttacker = true;
			else if ( Before( actor, attacker ) ) attackerIndex++;
			count++;
		}

		if ( players )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Include( player.GameObject );
			if ( !foundCurrent || !foundAttacker ) return (-1, -1, count);
		}
		else
		{
			foreach ( var (actor, type) in _candidates )
				if ( type != RobotIndex && ValidTarget( actor ) ) Include( actor );
			if ( !foundCurrent ) Include( current );
			if ( !foundAttacker ) Include( attacker );
		}
		return (ownerIndex, attackerIndex, count);
	}

	/// <summary>Descent_AlertFromWeaponHit.</summary>
	void AlertFromWeaponHit( GameObject attacker )
	{
		var current = Enemy;
		if ( ValidTarget( attacker ) ) NotifySleepingAllies( attacker, AimCenter( attacker ) );
		RecordAwarenessEvent( 4, WorldPosition, attacker );
		if ( !ShouldTransferTarget( attacker, current, Game.Random ) )
		{
			_hitTarget = current;
			_hitTargetUntil = Time.Now + 3;
			_hitPosition = null;
			_alertTarget = current;
			return;
		}
		_alertPosition = AimCenter( attacker );
		_alertUntil = Time.Now + 3;
		_hitTarget = attacker;
		_hitTargetUntil = _alertUntil;
		_hitPosition = _alertPosition;
		NotifySleepingAllies( attacker, _hitPosition.Value );
		_huntTarget = attacker;
		_pursuitUntil = Time.Now + HuntMemory;
		Enemy = attacker;
	}

	static bool HitAlerts( bool hitscan, Random random ) => !hitscan || random.Int( 0, 32767 ) <= 3276;

	/// <summary>Descent_RegisterDirectWeaponHit.</summary>
	internal void RegisterDirectWeaponHit( GameObject attacker, bool isHitscanBullet, Vector3? position )
	{
		if ( IsBoss ) _bossHit = true;
		if ( !ValidTarget( attacker ) ) return;
		PlayWeaponHitEffect( position );
		if ( !HitAlerts( isHitscanBullet, Game.Random ) ) return;
		_animationReaction = null;
		AlertFromWeaponHit( attacker );
	}

	/// <summary>Fired for every robot awareness event (the addon's DescentAwarenessEvent hook).</summary>
	public static event Action<DescentRobot, int, Vector3, GameObject> AwarenessEvent;

	/// <summary>Descent_RecordAwarenessEvent.</summary>
	internal void RecordAwarenessEvent( int level, Vector3? positionOrNull, GameObject target )
	{
		if ( level >= 2 ) DescentCloak.RefreshBelief( target );
		if ( (int)MathF.Floor( Game.Random.Int( 0, 32767 ) * (level + 4) / 32768f ) > 4 )
			OverallAgitation = MathF.Min( OverallAgitation + 1, 100 );
		var position = positionOrNull ?? WorldPosition;
		if ( ValidTarget( target ) )
		{
			ReceiveAwarenessEvent( level, position, target );
			foreach ( var robot in Scene.GetAllComponents<DescentRobot>() )
			{
				if ( robot == this || robot.Dead || robot.Health <= 0 ) continue;
				if ( Vector3.DistanceBetween( position, robot.WorldPosition ) > AlertRadius ) continue;
				robot.ReceiveAwarenessEvent( level == 4 ? 3 : level, position, target );
			}
		}
		else RaiseAwareness( level );
		AwarenessEvent?.Invoke( this, level, position, target );
	}

	/// <summary>Descent_AlertFromContact / OnTouch.</summary>
	internal void OnContact( GameObject ent )
	{
		if ( !ent.IsValid() ) return;
		ent = Actor( ent );
		if ( IsLiveTarget( ent ) ) RefreshCloakBelief( ent, true );
		if ( ent.Components.Get<PlayerController>() is not null && ValidTarget( ent ) )
		{
			RecordAwarenessEvent( 3, WorldPosition, ent );
			Enemy = ent;
		}
	}

	// ----- Per-think perception (Descent_UpdatePerception) -----

	void UpdatePerception( float dt )
	{
		int awareness = _awareness;
		if ( awareness > 0 )
		{
			_awarenessTime -= dt;
			if ( _awarenessTime <= 0 )
			{
				_awareness = awareness - 1;
				_awarenessTime = 2;
			}
		}
		float now = Time.Now;
		var current = Enemy;
		GameObject nearest = null, nearestVisible = null;
		float nearestDistance = float.MaxValue, visibleDistance = float.MaxValue;
		var origin = Center;

		bool hasCurrent = ValidTarget( current );
		if ( HasRangeAttack && Info.AttackType != 1 && hasCurrent && now >= _nextFire
			&& WorldPosition.Distance( TargetPosition( current ) ) < RangeAttackMaxDistance )
		{
			var muzzle = NextGunPosition().Position;
			if ( CheckMuzzle( muzzle ) ) origin = muzzle;
		}

		// SceneTrace is a value type. Only reuse the observer's filters and box
		// for this pass. Each query starts fresh, including its pane ignore list.
		var line = SightLine();
		var sight = line.Size( SightHull );
		var hitTarget = _hitTarget;
		bool hitTargetActive = now < _hitTargetUntil && ValidTarget( hitTarget );
		bool locked = hitTargetActive;
		// A forced scan overwrites the previous result. At fixed simulation
		// time awareness can fall only once its timer expires. Keep a full
		// maximum flight step in reserve at the transition to cached sight.
		float forcedFor = _awareness >= 3 && Scene.IsFixedUpdate && Time.Delta >= 0.001f
			? _awarenessTime - 0.2f : 0;
		foreach ( var (ent, type) in _candidates )
		{
			if ( type == RobotIndex || !ValidTarget( ent ) ) continue;
			// High awareness forces a fresh check even within the same tick.
			(float NextTime, int Visibility, float UpdatedAt) check = default;
			bool due = _awareness >= 3 || !_sightChecks.TryGetValue( ent, out check ) || now >= check.NextTime;
			// The nearest (including hidden) fallback is only used without an
			// enemy. A cached non-visible robot cannot win nearestVisible.
			// Still sample cloaks for belief drift and foreign actors for custom aim.
			var robot = ent.GetComponent<DescentRobot>();
			bool bystander = ent != current && ent != hitTarget && robot is { Cloaked: false }
				&& !DescentCloak.IsCloaked( ent );
			if ( !due && hasCurrent && check.Visibility != 2 && bystander ) continue;
			// Even the longest Lua sight interval (2 s) expires before the
			// forced scans end. A locked enemy excludes every other winner.
			if ( locked && forcedFor > 2 && bystander )
			{
				_sightChecks.Remove( ent );
				continue;
			}
			var position = ResolveTarget( ent, robot, line );
			float distance = QuickMagnitude( position - origin ) / UnitScale;
			if ( distance < nearestDistance ) { nearest = ent; nearestDistance = distance; }
			if ( due )
			{
				float interval = distance > 250 ? 2 : distance > 150 ? 1 : distance > 100 ? 0.5f : 0;
				// No later reader can use an expired entry. Preserve strict
				// first-in-order ties and always trace the current enemy for
				// friendly blockers. Cloaks and foreign aim can have side effects.
				if ( bystander && forcedFor > interval
					&& (locked || distance >= visibleDistance) )
				{
					_sightChecks.Remove( ent );
					continue;
				}
				// No simulation step between distance and hull trace. Robot aim and
				// cloak beliefs are stable here. Foreign NPCs can override EyePosition.
				var (visibility, _) = robot is not null
					? TraceVisibility( ent, origin, position, sight )
					: Visibility( ent, origin );
				check = (now + interval, visibility, now);
				_sightChecks[ent] = check;
			}
			if ( due && ent == current && check.Visibility == 2 ) locked = true;
			if ( check.Visibility == 2 && distance < visibleDistance ) { nearestVisible = ent; visibleDistance = distance; }
		}

		if ( hitTargetActive && current != hitTarget )
		{
			Enemy = hitTarget;
			current = hitTarget;
		}

		int currentVisibility = 0;
		if ( ValidTarget( current ) )
			currentVisibility = _sightChecks.TryGetValue( current, out var c ) && c.UpdatedAt == now ? c.Visibility : Visibility( current, origin ).Item1;
		bool retainEnemy = currentVisibility == 2;
		var checkedEnemy = current;
		if ( nearestVisible.IsValid() && !hitTargetActive && !retainEnemy )
		{
			if ( current != nearestVisible ) Enemy = nearestVisible;
		}

		current = Enemy;
		if ( ValidTarget( current ) )
		{
			if ( _voiceTarget != current )
			{
				_voiceTarget = current;
				_previousVisibility = 0;
			}
			Visibility_ = current == checkedEnemy ? currentVisibility : Visibility( current, origin ).Item1;
			UpdateRobotVoice( Visibility_, _previousVisibility, now );
			if ( Visibility_ > 0 )
			{
				_lastVisibleTime = _voiceLastSeen = now;
				if ( now >= _nextIntruderReport || current.GetComponent<DescentRobot>() is not { Cloaked: false } ||
					DescentCloak.IsCloaked( current ) )
					NotifySleepingAllies( current, TargetPosition( current ) );
			}
		}
		else
		{
			_voiceTarget = null;
			Visibility_ = 0;
			if ( nearest.IsValid() && (nearestDistance < 120 + 20 * Difficulty || _awareness >= 3) && Visibility( nearest, origin ).Item1 > 0 )
				FaceDirection( QuickDirection( TargetPosition( nearest ) - origin ), Profile.turnTime, dt );
		}
		UpdateAwarenessState( Visibility_ );
		UpdateEnemyMemory( now );
	}

	/// <summary>
	/// VJBase forgets an enemy it hasn't seen for EnemyTimeout seconds, or one that has died; the addon sets
	/// EnemyTimeout from descent_hunt_memory and extends it to the hunt/heard deadlines (OnThinkActive).
	/// </summary>
	void UpdateEnemyMemory( float now )
	{
		var enemy = Enemy;
		if ( !enemy.IsValid() ) return;
		if ( !LivingActor( enemy ) || enemy.Tags.Has( "notarget" ) ) { Enemy = null; return; }
		float timeout = HuntMemory;
		if ( ValidTarget( enemy ) )
		{
			float deadline = MathF.Max( _huntTarget == enemy ? _pursuitUntil : 0, _heardTarget == enemy ? _heardUntil : 0 );
			if ( deadline > now ) timeout = MathF.Max( timeout, deadline - _lastVisibleTime );
		}
		if ( now - _lastVisibleTime > timeout && Visibility_ == 0 ) Enemy = null;
	}
}
