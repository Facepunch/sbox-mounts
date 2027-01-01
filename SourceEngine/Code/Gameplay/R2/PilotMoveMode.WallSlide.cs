using System;

namespace Source1.R2;

/// <summary>Bounded continuation of an existing wall contact, not a wall acquisition or movement motor.</summary>
internal static class PilotWallAdhesion
{
	// s&box PlayerController's trace separation. Numerical boundary tolerance only, not a grab range.
	const float TraceSeparation = 0.03125f;
	const float DirectionEpsilon = 0.00001f;

	internal readonly record struct Contact( Collider Collider, PhysicsBody Body, Vector3 Point, Vector3 Normal )
	{
		internal Vector3 FlatNormal => Normal.WithZ( 0 ).Normal;
		internal bool HasSupport => Collider.IsValid() || Body.IsValid();

		internal bool IsSameSupport( in Contact other ) => Collider.IsValid() || other.Collider.IsValid()
			? Collider.IsValid() && Collider == other.Collider
			: Body.IsValid() && Body == other.Body;
	}

	internal static bool TryGetContact( in SceneTraceResult hit, float radius, float maxDistance, out Contact contact )
	{
		contact = default;
		if ( !PilotMoveMode.IsRunnableWallHit( hit ) ) return false;
		var normal = hit.Normal.Normal;
		// A sphere trace ends at the sphere center; a ray has radius zero.
		var point = hit.EndPosition - normal * radius;
		var offset = hit.StartPosition - point;
		var distance = offset.Length;
		if ( !(distance > TraceSeparation && distance <= maxDistance) || !(Vector3.Dot( offset, normal ) > 0f) ) return false;
		contact = new( hit.Collider, hit.Body, point, normal );
		return contact.HasSupport;
	}

	internal static bool IsLocalConvexTurn( Vector3 previousNormal, Vector3 candidateNormal, Vector3 delta, Vector3 travel,
		float minCos, float maxDistance )
	{
		var angle = Vector3.Dot( previousNormal, candidateNormal );
		var deltaSq = delta.LengthSquared;
		if ( !(angle >= minCos && angle < 1f) || !(deltaSq <= maxDistance * maxDistance) ) return false;
		var previousPlane = Vector3.Dot( delta, previousNormal );
		var nextPlane = Vector3.Dot( -delta, candidateNormal );
		if ( previousPlane > TraceSeparation || nextPlane > TraceSeparation
			|| MathF.Min( previousPlane, nextPlane ) >= -TraceSeparation ) return false;
		return travel.LengthSquared < 0.5f || Vector3.Dot( candidateNormal, travel ) > 0f;
	}

	internal static bool HasLocalBridge( PilotMoveMode host, in Contact previous, in Contact candidate, float maxDistance )
	{
		if ( !previous.IsSameSupport( candidate ) ) return false;
		var delta = candidate.Point - previous.Point;
		if ( delta.WithZ( 0 ).LengthSquared > maxDistance * maxDistance ) return false;
		var outward = (previous.Normal + candidate.Normal).Normal;
		if ( outward.LengthSquared < 0.5f ) return false;
		// The midpoint of a convex chord is inside or on the same support. A second sample rejects empty seams.
		var middle = candidate.Point - delta * 0.5f;
		var hit = host.TraceWallRay( middle + outward * (maxDistance - TraceSeparation), middle - outward * TraceSeparation );
		return TryGetContact( hit, 0f, maxDistance, out var bridge ) && candidate.IsSameSupport( bridge )
			&& Vector3.Dot( bridge.Normal, outward ) >= host.Settings.WallrunAngleChangeMinCos
			&& Vector3.Dot( bridge.Point - previous.Point, previous.Normal ) <= TraceSeparation
			&& Vector3.Dot( bridge.Point - candidate.Point, candidate.Normal ) <= TraceSeparation;
	}

	internal static bool TryProbeAround( PilotMoveMode host, Vector3 origin, in Contact previous,
		Vector3 wallNormal, Vector3 travel, float maxDistance, out Contact candidate )
	{
		candidate = default;
		if ( !previous.HasSupport || travel.LengthSquared < 0.5f || !(maxDistance > TraceSeparation) ) return false;
		// Shaped proximity casts are unavailable here, so probe toward the last witness and one trailing diagonal.
		var oldNormal = previous.FlatNormal;
		var tangent = PilotParkourRules.WallTangent( oldNormal, travel );
		var minCos = host.Settings.WallrunAngleChangeMinCos;
		var sideSin = MathF.Sqrt( MathF.Max( 0f, 1f - minCos * minCos ) );
		var witnessOffset = (previous.Point - origin).WithZ( 0 );
		ReadOnlySpan<Vector3> directions =
		[
			witnessOffset.LengthSquared <= maxDistance * maxDistance ? witnessOffset.Normal : Vector3.Zero,
			-oldNormal * minCos - tangent * sideSin
		];
		foreach ( var direction in directions )
		{
			if ( direction.LengthSquared < 0.5f || Vector3.Dot( direction, -oldNormal ) + DirectionEpsilon < minCos ) continue;
			var hit = host.TraceWallRay( origin, origin + direction * maxDistance );
			if ( !TryGetContact( hit, 0f, maxDistance, out var next ) || !previous.IsSameSupport( next ) ) continue;
			if ( Vector3.Dot( wallNormal, next.Normal ) < minCos ) continue;
			if ( !IsLocalConvexTurn( previous.Normal, next.Normal, next.Point - previous.Point, tangent, minCos, maxDistance )
				|| !HasLocalBridge( host, previous, next, maxDistance ) ) continue;
			candidate = next;
			return true;
		}
		return false;
	}
}

/// <summary>
/// Owns Pilot wallrun attachment, retail wall-plane propulsion, tight proximity probing, angular curvature
/// limiting (wallrun_rotateMaxRate), convex continuation, and lateral trim-obstacle gliding.
/// </summary>
internal sealed class PilotWallrunController
{
	const float FootstepInterval = 0.22f;
	const float GapGraceSeconds = 0.035f;
	const float MaxTrimStepOut = 10f;
	const float ProbeRadius = 2.5f;
	const float WallStickStandoff = 0.25f;
	const float WallHugClearance = 0.15f;
	const float RetailWaistProbeHeight = 16f;
	const float RetailTopEdgeProbeHeight = 32f;
	const float SphereEdgeNormalMinCos = 0.995f;

	internal bool IsActive { get; private set; }
	internal Vector3 WallNormal { get; private set; }
	internal Vector3 PredictedWallNormal { get; private set; }
	internal Vector3 TravelDir { get; private set; }
	internal Vector3 HugVelocity { get; private set; }
	internal float WallSide { get; private set; }
	internal float Elapsed { get; private set; }

	float _pushAwayTime;
	bool _pushingAway;
	float _lostTime;
	bool _missingUpperWall;
	bool _glidedThisStep;
	PilotWallAdhesion.Contact _contact;
	TimeSince _sinceFootstep = 10f;

	internal void Reset()
	{
		IsActive = false;
		WallNormal = Vector3.Zero;
		PredictedWallNormal = Vector3.Zero;
		TravelDir = Vector3.Zero;
		HugVelocity = Vector3.Zero;
		WallSide = 0f;
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		_contact = default;
		_sinceFootstep = 10f;
	}

	internal void ClearPrediction() => PredictedWallNormal = Vector3.Zero;

	/// <summary>
	/// Retail 0x18020E7E0 wallrun_viewTiltPredictTime (0.25s): sweeps the airborne hull along its
	/// upcoming ballistic arc and records the predicted wall normal so the camera starts tilting before touch.
	/// </summary>
	internal void UpdateTiltPrediction( PilotMoveMode host )
	{
		PredictedWallNormal = Vector3.Zero;
		if ( IsActive || host.IsWallrunBlockedByWalkOff ) return;
		var settings = host.Settings;
		var predictTime = settings.WallrunViewTiltPredictTime;
		if ( predictTime <= 0f ) return;

		var vel = host.Controller.Body.Velocity;
		var flatVel = vel.WithZ( 0 );
		if ( flatVel.LengthSquared < 1600f ) return;

		var hullStart = host.WorldPosition;
		var predictedEnd = hullStart + vel * predictTime
			- Vector3.Up * (0.5f * settings.Gravity * predictTime * predictTime);
		var hit = host.TracePilotHull( hullStart, predictedEnd );
		if ( hit.Hit && hit.Fraction < 1f
			&& TryAcceptEntryHit( host, hit, flatVel, host.EyeForwardFlat(), out var contact ) )
		{
			PredictedWallNormal = contact.Normal;
		}
	}

	internal bool TryStart( PilotMoveMode host )
	{
		if ( host.IsWallrunBlockedByWalkOff ) return false;

		var settings = host.Settings;
		var body = host.Controller.Body;
		var flatVel = body.Velocity.WithZ( 0 );
		var eyeForward = host.EyeForwardFlat();
		var eyeRight = Vector3.Cross( eyeForward, Vector3.Up ).Normal;
		var wallDistLimit = settings.WallrunAllowedWallDist;
		var hullStart = host.WorldPosition;

		// Probe travel, look, sides and diagonals (wallrun_minAngle_air = 180 deg).
		var velDir = flatVel.LengthSquared >= 100f ? flatVel.Normal : Vector3.Zero;
		ReadOnlySpan<Vector3> probeDirs =
		[
			velDir,
			eyeForward,
			eyeRight,
			-eyeRight,
			(eyeForward + eyeRight).Normal,
			(eyeForward - eyeRight).Normal
		];

		SceneTraceResult best = default;
		var found = false;
		PilotWallAdhesion.Contact entryContact = default;
		if ( host.StaticMove.TryConsumeAirWallHit( out var airHit )
			&& TryAcceptEntryHit( host, airHit, flatVel, eyeForward, out var airContact ) )
		{
			best = airHit;
			entryContact = airContact;
			found = true;
		}
		foreach ( var dir in probeDirs )
		{
			if ( dir.LengthSquared < 0.25f ) continue;
			var hit = host.TracePilotHull( hullStart, hullStart + dir * wallDistLimit );
			if ( !TryAcceptEntryHit( host, hit, flatVel, eyeForward, out var contact ) ) continue;
			if ( !found || hit.Distance < best.Distance )
			{
				best = hit;
				entryContact = contact;
				found = true;
			}
		}

		if ( !found ) return false;

		host.Slide.End( host, playStopSound: false );
		IsActive = true;
		WallNormal = entryContact.Normal;
		_contact = entryContact;
		TravelDir = PilotParkourRules.WallTangent( WallNormal, flatVel.LengthSquared > 900f ? flatVel : eyeForward );
		HugVelocity = Vector3.Zero;
		WallSide = PilotParkourRules.WallSide( TravelDir, WallNormal );
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		_sinceFootstep = 0f;
		host.OnWallAttached();

		// Retail starts this tick's first half-gravity in air, before the wall-attachment transition.
		var entryVelocity = body.Velocity;
		entryVelocity.z -= settings.Gravity * Math.Clamp( Time.Delta, 0.0001f, 0.05f ) * 0.5f;
		body.Velocity = PilotParkourRules.ComputeWallrunStartVelocity( entryVelocity, WallNormal, settings );
		host.Controller.PreventGrounding( 0.15f );
		host.Parkour?.StartWallrunJetSound();
		host.Parkour?.PlayMovementSound( settings.SoundWallrunImpact );
		host.SyncParkourState();
		return true;
	}

	internal void StepVelocity( PilotMoveMode host, Rigidbody body, float dt )
	{
		var settings = host.Settings;
		var next = PilotParkourRules.StepWallrunVelocity(
			body.Velocity, WallNormal, host.RawInput, host.Controller.EyeTransform.Rotation, Elapsed, settings, dt );
		if ( _missingUpperWall )
			next = PilotParkourRules.ClampWallrunTopEdgeVelocity( next, PilotParkourRules.WallrunAvoidWallTopDecel, dt );
		body.Velocity = next + HugVelocity;
		if ( next.WithZ( 0 ).LengthSquared > 1f )
			TravelDir = PilotParkourRules.WallTangent( WallNormal, next );
		WallSide = PilotParkourRules.WallSide( TravelDir, WallNormal );
	}

	internal void UpdateAttachment( PilotMoveMode host, float dt )
	{
		var settings = host.Settings;
		Elapsed += dt;
		HugVelocity = Vector3.Zero;
		_glidedThisStep = false;

		// Crouch drops cleanly off the wall.
		if ( host.DuckHeld() )
		{
			Detach( host, pushAway: true );
			return;
		}

		// Pushing away (looking away + W or strafing away) detaches after strictly more than 0.05s.
		if ( PilotParkourRules.IsPushingAwayFromWall( host.WishDir, WallNormal ) )
		{
			_pushAwayTime = PilotParkourRules.AdvanceWallPushAwayTime( _pushAwayTime, _pushingAway, dt );
			_pushingAway = true;
			if ( _pushAwayTime > settings.WallrunPushAwayFallOffTime )
			{
				Detach( host, pushAway: true );
				return;
			}
		}
		else
		{
			_pushAwayTime = 0f;
			_pushingAway = false;
		}

		if ( Elapsed >= settings.WallrunTimeLimit )
		{
			Detach( host, pushAway: true );
			return;
		}

		// Check floor contact below feet to transition cleanly back to ground.
		if ( host.Controller.Body.Velocity.z <= 10f )
		{
			var floorHit = host.TracePilotHull( host.WorldPosition + Vector3.Up * 2f, host.WorldPosition - Vector3.Up * 6f );
			if ( floorHit.Hit && !floorHit.StartedSolid && floorHit.Normal.z >= PilotParkourRules.WalkableNormalZ )
			{
				End( host );
				return;
			}
		}

		var maxWallDist = host.BodyHalfWidth + settings.WallrunAllowedWallDist;
		if ( !TryProbeAttachedWall( host, maxWallDist, out var contact, out var wallDist ) )
		{
			_missingUpperWall = false;
			_lostTime += dt;
			if ( _lostTime >= GapGraceSeconds )
			{
				Detach( host, pushAway: true );
				return;
			}
		}
		else
		{
			_lostTime = 0f;
			_contact = contact;
			WallNormal = PilotParkourRules.RotateWallNormal( WallNormal, contact.Normal, settings.WallrunRotateMaxRate, dt );
			TravelDir = PilotParkourRules.WallTangent( WallNormal, TravelDir );
			WallSide = PilotParkourRules.WallSide( TravelDir, WallNormal );

			// When ascending and no wall remains at +32, bleed upward speed.
			_missingUpperWall = host.Controller.Body.Velocity.z > 0f
				&& !HasWallAtHeight( host, RetailTopEdgeProbeHeight, maxWallDist );

			if ( !host.StaticMove.LastStepUsedStaticMove )
			{
				var minStandoff = host.BodyHalfWidth + WallHugClearance;
				if ( wallDist < minStandoff )
					HugVelocity = WallNormal * Math.Clamp( (minStandoff - wallDist) * 14f, 0f, 80f );
			}
		}

		if ( _sinceFootstep >= FootstepInterval && host.Controller.Body.Velocity.WithZ( 0 ).Length > 120f )
		{
			_sinceFootstep = 0f;
			host.Parkour?.PlayMovementSound( settings.SoundWallrunFootstep );
		}
	}

	/// <summary>After physics integration, sweeps the hull along -WallNormal and snaps flush to the wall.</summary>
	internal void StickToWall( PilotMoveMode host )
	{
		if ( !IsActive || _pushingAway || _lostTime > 0f || _glidedThisStep || WallNormal.LengthSquared < 0.5f ) return;
		var body = host.Controller.Body;
		if ( !body.IsValid() ) return;

		var settings = host.Settings;
		var normal = WallNormal.Normal;
		if ( Vector3.Dot( body.Velocity, normal ) > 1f ) return;

		var start = host.WorldPosition;
		var stickRange = MathF.Max( settings.StepHeight, settings.WallrunAllowedWallDist );
		var hit = host.TracePhysicalHull( start, start - normal * stickRange );
		if ( !PilotMoveMode.IsRunnableWallHit( hit ) ) return;

		var pull = PilotParkourRules.ComputeWallStickPullDistance(
			hit.Distance, hit.Fraction, hit.StartedSolid, normal, hit.Normal, body.Velocity, settings, WallStickStandoff );
		if ( pull <= 0f ) return;

		var target = start - normal * pull;
		body.WorldPosition = target;
		host.WorldPosition = target;
		if ( TryMakeHullContact( hit, out var contact ) )
			_contact = contact;
	}

	internal void TryGlideObstacle( PilotMoveMode host )
	{
		if ( TravelDir.LengthSquared < 0.5f || WallNormal.LengthSquared < 0.5f ) return;
		var speed = host.Controller.Body.Velocity.WithZ( 0 ).Length;
		if ( speed < 60f ) return;

		var dt = Math.Clamp( Time.Delta, 0.008f, 0.035f );
		var lookAhead = Math.Clamp( speed * dt + 8f, 10f, 24f );
		var forwardHit = host.TracePilotHull( host.WorldPosition, host.WorldPosition + TravelDir * lookAhead );
		if ( !forwardHit.Hit || forwardHit.StartedSolid ) return;
		if ( Vector3.Dot( forwardHit.Normal.WithZ( 0 ), TravelDir ) > -0.25f ) return;

		ReadOnlySpan<float> stepOuts = [4f, 8f, MaxTrimStepOut];
		foreach ( var step in stepOuts )
		{
			var shifted = host.WorldPosition + WallNormal * step;
			var sideCheck = host.TracePhysicalHull( host.WorldPosition, shifted );
			if ( sideCheck.Hit || sideCheck.StartedSolid ) continue;

			var clearCheck = host.TracePilotHull( shifted, shifted + TravelDir * lookAhead );
			if ( !clearCheck.Hit && !clearCheck.StartedSolid || clearCheck.Fraction > forwardHit.Fraction + 0.35f )
			{
				host.Controller.Body.WorldPosition = shifted;
				host.WorldPosition = shifted;
				_glidedThisStep = true;
				return;
			}
		}
	}

	internal void Detach( PilotMoveMode host, bool pushAway )
	{
		if ( !IsActive ) return;
		var wallNormal = WallNormal;
		host.RecordPreviousWall( wallNormal );
		End( host );
		host.SetWallRepel( host.Settings.WallrunRepelTime );
		if ( pushAway )
			host.Controller.Body.Velocity = PilotParkourRules.ApplyWallFallAwayVelocity(
				host.Controller.Body.Velocity, wallNormal, host.Settings.WallrunFallAwaySpeed );
	}

	internal void End( PilotMoveMode host )
	{
		if ( !IsActive ) return;
		IsActive = false;
		TravelDir = Vector3.Zero;
		HugVelocity = Vector3.Zero;
		Elapsed = 0f;
		_pushAwayTime = 0f;
		_pushingAway = false;
		_lostTime = 0f;
		_missingUpperWall = false;
		_glidedThisStep = false;
		_contact = default;
		host.Parkour?.StopWallrunJetSound();
	}

	bool HasWallAtHeight( PilotMoveMode host, float heightOffset, float maxWallDist )
	{
		var origin = host.WorldPosition + Vector3.Up * heightOffset;
		var hit = host.TraceWallRay( origin, origin - WallNormal * maxWallDist );
		if ( PilotWallAdhesion.TryGetContact( hit, 0f, maxWallDist, out var candidate )
			&& Vector3.Dot( WallNormal, candidate.Normal ) >= host.Settings.WallrunAngleChangeMinCos )
			return true;

		var reach = host.Settings.WallrunAllowedWallDist;
		var boxHalf = MathF.Max( 4f, host.BodyHalfWidth * 0.75f );
		var boxHit = host.TraceWallBox( origin, origin - WallNormal * reach, boxHalf, 8f );
		return PilotMoveMode.IsRunnableWallHit( boxHit )
			&& Vector3.Dot( WallNormal, boxHit.Normal.Normal ) >= host.Settings.WallrunAngleChangeMinCos;
	}

	bool TryProbeAttachedWall( PilotMoveMode host, float maxWallDist,
		out PilotWallAdhesion.Contact contact, out float wallDistance )
	{
		contact = default;
		wallDistance = maxWallDist;
		var minCos = host.Settings.WallrunAngleChangeMinCos;
		var h = host.Controller.CurrentHeight;
		var chest = host.WorldPosition + Vector3.Up * (h * 0.58f);
		var waist = host.WorldPosition + Vector3.Up * MathF.Min( RetailWaistProbeHeight, h * 0.35f );
		ReadOnlySpan<Vector3> origins = [chest, waist];

		var found = false;
		foreach ( var origin in origins )
		{
			var hit = host.TraceWallRay( origin, origin - WallNormal * maxWallDist );
			if ( !PilotWallAdhesion.TryGetContact( hit, 0f, maxWallDist, out var candidate ) ) continue;
			if ( Vector3.Dot( WallNormal, candidate.Normal ) < minCos || hit.Distance > wallDistance ) continue;
			wallDistance = hit.Distance;
			contact = candidate;
			found = true;
		}
		if ( found ) return true;

		var traceDist = MathF.Max( 1f, maxWallDist - ProbeRadius );
		foreach ( var origin in origins )
		{
			var hit = host.TraceWallSphere( origin, origin - WallNormal * traceDist, ProbeRadius );
			if ( !PilotWallAdhesion.TryGetContact( hit, ProbeRadius, maxWallDist, out var candidate ) ) continue;
			var distance = hit.Distance + ProbeRadius;
			if ( Vector3.Dot( WallNormal, candidate.Normal ) < SphereEdgeNormalMinCos || distance > wallDistance ) continue;
			wallDistance = distance;
			contact = candidate;
			found = true;
		}
		if ( found ) return true;

		var hullHit = host.TracePilotHull( host.WorldPosition, host.WorldPosition - WallNormal * host.Settings.WallrunAllowedWallDist );
		if ( TryMakeHullContact( hullHit, out var hullContact )
			&& Vector3.Dot( WallNormal, hullContact.Normal ) >= minCos )
		{
			wallDistance = host.PilotHullHalfWidth + hullHit.Distance;
			contact = hullContact;
			return true;
		}

		return !_pushingAway
			&& PilotWallAdhesion.TryProbeAround( host, chest, _contact, WallNormal, TravelDir, maxWallDist, out contact );
	}

	static bool TryAcceptEntryHit( PilotMoveMode host, in SceneTraceResult hit, Vector3 flatVel, Vector3 eyeForward,
		out PilotWallAdhesion.Contact contact )
	{
		contact = default;
		if ( !TryMakeHullContact( hit, out var candidate ) ) return false;
		if ( host.IsSameWallBlocked( candidate.Normal ) ) return false;

		var candidateNormal = candidate.Normal;
		if ( PilotParkourRules.IsPushingAwayFromWall( host.WishDir, candidateNormal ) ) return false;

		var outwardVel = Vector3.Dot( flatVel, candidateNormal );
		var pushingIntoWall = host.WishDir.LengthSquared > 0.01f && Vector3.Dot( host.WishDir, candidateNormal ) < -0.15f;
		if ( outwardVel > 25f && !pushingIntoWall ) return false;
		if ( flatVel.LengthSquared < 100f && !pushingIntoWall ) return false;

		// Pushing and facing straight into a short ledge (within 50 deg) with no wall at head height yields to mantle.
		var normalFlat = candidateNormal.WithZ( 0 );
		if ( normalFlat.LengthSquared > 0.01f )
		{
			var intoWall = -normalFlat.Normal;
			var wishFlat = host.WishDir.WithZ( 0 );
			var pushingStraightIn = wishFlat.LengthSquared > 0.01f
				&& Vector3.Dot( wishFlat.Normal, intoWall ) >= PilotParkourRules.AutoMantleMaxAngleCos;
			var lookingStraightIn = Vector3.Dot( eyeForward, intoWall ) >= PilotParkourRules.AutoMantleMaxAngleCos;
			if ( pushingStraightIn && lookingStraightIn )
			{
				var headHeight = MathF.Max( 32f, host.Controller.CurrentHeight - host.BodyHalfWidth );
				var headOrigin = host.WorldPosition + Vector3.Up * headHeight;
				var maxWallDist = host.BodyHalfWidth + host.Settings.WallrunAllowedWallDist;
				var headHit = host.TraceWallRay( headOrigin, headOrigin + intoWall * maxWallDist );
				if ( !PilotMoveMode.IsRunnableWallHit( headHit ) )
					return false;
			}
		}

		contact = candidate;
		return true;
	}

	static bool TryMakeHullContact( in SceneTraceResult hit, out PilotWallAdhesion.Contact contact )
	{
		contact = default;
		if ( !PilotMoveMode.IsRunnableWallHit( hit ) ) return false;
		if ( hit.Normal.LengthSquared < 0.01f ) return false;
		contact = new( hit.Collider, hit.Body, hit.HitPosition, hit.Normal.Normal );
		return contact.HasSupport;
	}
}

/// <summary>Owns Pilot slide initiation, boost cooldown, slope-projected friction, and visual blend factor.</summary>
internal sealed class PilotSlideController
{
	internal bool IsActive { get; private set; }
	internal Vector3 Direction { get; private set; }
	internal float Blend { get; set; }
	internal bool HasActiveBoost { get; private set; }
	internal float BoostDelta { get; private set; }
	internal float ElapsedSinceStart => _sinceStart;

	TimeSince _sinceStart = 10f;

	internal void Reset()
	{
		IsActive = false;
		Direction = Vector3.Zero;
		Blend = 0f;
		HasActiveBoost = false;
		BoostDelta = 0f;
	}

	internal void ConsumeBoost()
	{
		HasActiveBoost = false;
		BoostDelta = 0f;
	}

	internal void Start( PilotMoveMode host )
	{
		var settings = host.Settings;
		var body = host.Controller.Body;
		var canBoost = _sinceStart > settings.SlideBoostCooldown;
		var support = host.Controller.IsOnGround ? host.Controller.GroundVelocity : Vector3.Zero;
		var relative = host.UnprojectFromGroundPlane( body.Velocity - support );
		var priorSpeed = relative.WithZ( 0 ).Length;
		var (nextVel, boosted) = PilotParkourRules.ApplySlideBoost( relative, canBoost, settings );
		// Records the active boost flag whenever off cooldown and stores the actual speed delta.
		HasActiveBoost = canBoost;
		BoostDelta = boosted ? MathF.Max( 0f, nextVel.WithZ( 0 ).Length - priorSpeed ) : 0f;
		// Every successful slide entry restarts the 2s cooldown, including unboosted landings.
		_sinceStart = 0f;
		body.Velocity = host.Controller.IsOnGround ? host.ProjectToGroundPlane( nextVel ) : nextVel + support;
		IsActive = true;
		host.OnSlideStarted();
		host.ClearDuckBuffer();
		Direction = nextVel.WithZ( 0 ).LengthSquared > 1f ? nextVel.WithZ( 0 ).Normal : host.EyeForwardFlat();
		if ( boosted )
			host.Parkour?.PlayMovementSound( settings.SoundSlideBoost1P, settings.SoundSlideBoost3P );
		host.Parkour?.PlayMovementSound( settings.SoundSlideStart1P );
	}

	internal void End( PilotMoveMode host, bool playStopSound )
	{
		if ( !IsActive ) return;
		IsActive = false;
		HasActiveBoost = false;
		BoostDelta = 0f;
		if ( playStopSound ) host.Parkour?.PlayMovementSound( host.Settings.SoundSlideStop1P );
	}

	internal bool StepVelocity( PilotMoveMode host, Rigidbody body, bool grounded, bool duckHeld, float dt )
	{
		if ( !IsActive ) return false;
		if ( !grounded )
		{
			End( host, playStopSound: false );
			return false;
		}

		var wantsStop = !duckHeld;
		var wishMagnitude = host.WishDir.Length;
		var maxWishSpeed = wishMagnitude > 0.0001f
			? host.Controller.WishVelocity.WithZ( 0 ).Length / wishMagnitude : host.Settings.CrouchSpeed;
		var relative = host.UnprojectFromGroundPlane( body.Velocity - host.Controller.GroundVelocity );
		var (nextVel, keepSliding) = PilotParkourRules.StepSlideVelocity(
			relative, host.Controller.GroundNormal, host.WishDir, wantsStop, host.Settings, dt, maxWishSpeed );
		body.Velocity = host.ProjectToGroundPlane( nextVel );
		if ( nextVel.WithZ( 0 ).LengthSquared > 1f )
			Direction = nextVel.WithZ( 0 ).Normal;
		if ( !keepSliding )
			End( host, playStopSound: true );
		return true;
	}

	internal void UpdateBlend( float dt )
	{
		var target = IsActive ? 1f : 0f;
		Blend = MathX.Lerp( Blend, target, Math.Clamp( dt * (IsActive ? 14f : 10f), 0f, 1f ), true );
	}
}

/// <summary>
/// Drives native Citizen/Human 3P body orientation, lean pitch/roll, synthetic climb velocity, and special movement states.
/// </summary>
internal sealed class PilotThirdPersonPoseController
{
	float _bodyPitch;
	float _bodyRoll;
	PilotDuckViewState _duckPose;

	internal void Reset()
	{
		_bodyPitch = 0f;
		_bodyRoll = 0f;
		_duckPose.Reset();
	}

	internal static PilotThirdPersonBodyPose ComputePose( PilotMoveMode host )
	{
		var wallrun = host.Wallrun;
		var mantle = host.Mantle;
		var slide = host.Slide;

		var activeNormal = wallrun.IsActive ? wallrun.WallNormal
			: mantle.IsActive ? mantle.WallNormal
			: Vector3.Zero;
		var wallSide = wallrun.IsActive ? wallrun.WallSide : 0f;

		return PilotParkourRules.ComputeThirdPersonBodyPose(
			mantle.IsActive, mantle.Progress, wallrun.IsActive,
			wallSide, activeNormal, slide.IsActive, slide.Blend, slide.Direction );
	}

	internal void RotateRenderBody( PilotMoveMode host, SkinnedModelRenderer renderer, Action<SkinnedModelRenderer> baseRotate )
	{
		var pose = ComputePose( host );

		// Strip previous pitch/roll so base yaw logic operates on a clean horizontal heading.
		var flatForward = renderer.WorldRotation.Forward.WithZ( 0 );
		var currentYaw = flatForward.LengthSquared > 0.001f
			? Rotation.LookAt( flatForward.Normal, Vector3.Up ).Yaw()
			: host.Controller.EyeTransform.Rotation.Yaw();
		renderer.WorldRotation = Rotation.FromYaw( currentYaw );

		var dt = Math.Clamp( Time.Delta, 0f, 0.05f );
		if ( pose.FacingDirection is { } facing )
		{
			var targetYaw = Rotation.LookAt( facing, Vector3.Up ).Yaw();
			renderer.WorldRotation = Rotation.Slerp( renderer.WorldRotation, Rotation.FromYaw( targetYaw ), Math.Clamp( dt * 12f, 0f, 1f ) );
		}
		else
		{
			baseRotate( renderer );
		}

		var tiltRate = Math.Clamp( dt * 14f, 0f, 1f );
		_bodyPitch = MathX.Lerp( _bodyPitch, pose.PitchDegrees, tiltRate, true );
		_bodyRoll = MathX.Lerp( _bodyRoll, pose.RollDegrees, tiltRate, true );
		if ( MathF.Abs( _bodyPitch ) > 0.05f || MathF.Abs( _bodyRoll ) > 0.05f )
		{
			var yaw = renderer.WorldRotation.Angles().yaw;
			renderer.WorldRotation = Rotation.FromYaw( yaw ) * Rotation.From( new Angles( _bodyPitch, 0f, _bodyRoll ) );
		}
	}

	internal static void UpdateAnimatorVelocity(
		PilotMoveMode host,
		SkinnedModelRenderer renderer,
		Action<SkinnedModelRenderer, string, float> setFloat )
	{
		if ( host.Mantle.IsActive && !host.Mantle.IsLedgeHang )
		{
			// Mantle interpolates position with zero rigidbody velocity; feed climb motion so Citizen pulls upward.
			setFloat( renderer, "move_x", 80f );
			setFloat( renderer, "move_y", 0f );
			setFloat( renderer, "move_z", 140f );
			setFloat( renderer, "move_groundspeed", 80f );
		}
		else if ( host.Mantle.IsLedgeHang )
		{
			setFloat( renderer, "move_x", 0f );
			setFloat( renderer, "move_y", 0f );
			setFloat( renderer, "move_z", 0f );
			setFloat( renderer, "move_groundspeed", 0f );
		}
		else if ( host.Wallrun.IsActive )
		{
			var speed = host.Controller.Velocity.WithZ( 0 ).Length;
			setFloat( renderer, "move_x", speed );
			setFloat( renderer, "move_groundspeed", speed );
		}
	}

	internal void UpdateAnimatorState(
		PilotMoveMode host,
		SkinnedModelRenderer renderer,
		Action<SkinnedModelRenderer, string, int> setInt,
		Action<SkinnedModelRenderer, string, bool> setBool,
		Action<SkinnedModelRenderer, string, float> setFloat )
	{
		var pose = ComputePose( host );
		var attached = host.Wallrun.IsActive || host.Mantle.IsActive;
		setInt( renderer, "special_movement_states", pose.SpecialMoveState );
		setBool( renderer, "b_climb", pose.Climbing );
		setBool( renderer, "b_grounded", host.Controller.IsOnGround || attached );
		var duck = _duckPose.Sample( Time.NowDouble, host.Controller.IsDucking || host.Slide.IsActive, fastDown: host.Slide.IsActive );
		setFloat( renderer, "duck", duck );
		setBool( renderer, "b_jump", !host.Controller.IsOnGround && !attached && host.Controller.Velocity.z > 40f );
		setBool( renderer, "b_noclip", false );
	}
}
