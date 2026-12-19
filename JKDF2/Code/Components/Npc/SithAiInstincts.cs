using System;
using Sandbox.Npcs;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>Registry mapping retail .AI instinct names to clean-room OpenJKDF2 instinct implementations.</summary>
internal static class SithAiInstinctRegistry
{
	private static readonly Dictionary<string, ISithInstinct> Registry = new( StringComparer.OrdinalIgnoreCase );

	public static ISithInstinct Resolve( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) )
			return null;

		if ( Registry.TryGetValue( name, out var existing ) )
			return existing;

		var created = CreateInstinct( name );
		if ( created is not null )
			Registry[created.Name] = created;
		return created;
	}

	private static ISithInstinct CreateInstinct( string name ) => name.ToLowerInvariant() switch
	{
		"lookfortarget" => new LookForTargetInstinct(),
		"listen" => new ListenInstinct(),
		"primaryfire" => new PrimaryFireInstinct(),
		"blindfire" => new BlindFireInstinct(),
		"follow" => new FollowInstinct(),
		"circlestrafe" => new CircleStrafeInstinct(),
		"opendoors" => new OpenDoorsInstinct(),
		"returnhome" => new ReturnHomeInstinct(),
		"retreat" => new RetreatInstinct(),
		"flee" => new FleeInstinct(),
		"dodge" => new DodgeInstinct(),
		"talk" => new TalkInstinct(),
		"roam" => new RoamInstinct(),
		"crouch" => new CrouchInstinct(),
		"randomturn" => new RandomTurnInstinct(),
		"withdraw" => new WithdrawInstinct(),
		"hitandrun" => new HitAndRunInstinct(),
		"sensedanger" => new SenseDangerInstinct(),
		"jump" => new JumpInstinct(),
		"lobfire" => new LobFireInstinct(),
		"turretfire" => new TurretFireInstinct(),
		"saberfighting" => new SaberFightingInstinct(),
		"forcepowers" => new ForcePowersInstinct(),
		"specialattack" => new SpecialAttackInstinct(),
		_ => null
	};
}

/// <summary>1. LookForTarget (p0: pollMs, p1: memoryTimeoutMs) — OpenJKDF2 sithAICmd.c:970.</summary>
internal sealed class LookForTargetInstinct : ISithInstinct
{
	public string Name => "LookForTarget";
	public SithAiMode UpdateModes => SithAiMode.Active | SithAiMode.Searching;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float pollSec = MathF.Max( 0.1f, entry.GetArg( 0, 500f ) / 1000f );
		float memorySec = entry.GetArg( 1, 0f ) / 1000f;
		state.NextUpdate = Time.Now + pollSec;

		if ( brain.Modes.HasFlag( SithAiMode.Active ) )
		{
			if ( !brain.IsLiveHostile( brain.CombatTarget ) )
			{
				brain.CombatTarget = null;
				brain.MoveTarget = null;
				brain.SetModes( SithAiMode.Searching, SithAiMode.TargetVisible | SithAiMode.Active | SithAiMode.HasFireTarget | SithAiMode.Attacking );
				return true;
			}

			brain.EvaluateTargetSight();
			if ( memorySec > 0f && (Time.Now - brain.TargetLastSeenTime) > memorySec )
			{
				brain.CombatTarget = null;
				brain.MoveTarget = null;
				brain.SetModes( SithAiMode.Searching, SithAiMode.TargetVisible | SithAiMode.Active | SithAiMode.HasFireTarget | SithAiMode.Attacking );
				return true;
			}

			return false;
		}

		// Searching: look for a hostile target passing FOV + LOS + stealth detection roll.
		var candidate = brain.FindBestHostileTarget();
		if ( !candidate.IsValid() )
			return false;

		var sight = brain.CheckSight( candidate, brain.Npc.EffectiveSightRange / brain.UnitScale, applyStealth: true, out _ );
		if ( sight != SithSightStatus.Visible )
			return false;

		brain.CombatTarget = candidate;
		brain.MoveTarget = candidate;
		brain.TargetLastKnownPos = SithAiBrain.GetTargetAimPoint( candidate );
		brain.TargetLastSeenTime = Time.Now;
		brain.MoveLastKnownPos = candidate.WorldPosition;
		brain.MoveLastSeenTime = Time.Now;

		brain.LookAtPosition( brain.TargetLastKnownPos );
		brain.Npc.Audio.PlayRandom( "alert", brain.Npc.EyePosition );
		brain.Npc.Audio.PlayFirst( "activate", brain.Npc.EyePosition );

		// Broadcast Channel 0 ally alert (3.0 JKU) so nearby Stormtroopers/Officers wake and engage!
		SithAwarenessSystem.Emit(
			brain.Npc.Scene,
			SithAwarenessChannel.Noise,
			brain.Npc.EyePosition,
			candidate,
			3.0f,
			brain.Npc.GameObject,
			1.5f );

		brain.SetModes(
			SithAiMode.Active | SithAiMode.HasFireTarget | SithAiMode.HasDest | SithAiMode.Attacking | SithAiMode.TargetVisible,
			SithAiMode.Searching );
		return true;
	}
}

/// <summary>2. Listen (p0: investigateChance, p1: moveDistJku) — OpenJKDF2 sithAICmd.c:834.</summary>
internal sealed class ListenInstinct : ISithInstinct
{
	public string Name => "Listen";
	public SithAiMode UpdateModes => SithAiMode.None;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.Damaged | SithAiEvent.Sound | SithAiEvent.Touched;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		if ( !brain.Modes.HasFlag( SithAiMode.Searching ) )
			return false;

		float investigateChance = entry.GetArg( 0, 0.5f );
		float stepDistJku = entry.GetArg( 1, 2.0f );

		if ( evt == SithAiEvent.Sound && data.Awareness is { } aw )
		{
			float hearRange = brain.Npc.EffectiveHearRange;
			float dist = brain.Npc.EyePosition.Distance( aw.Position );
			if ( dist > hearRange )
				return false;

			bool hasLos = brain.HasLineOfSightToPoint( brain.Npc.EyePosition, aw.Position, aw.Source );
			var toSound = (aw.Position - brain.Npc.EyePosition).WithZ( 0f );
			bool closeAhead = dist < brain.UnitScale && toSound.LengthSquared > 1e-4f &&
				Vector3.Dot( brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal, toSound.Normal ) > 0.5f;

			// Allow loud gunfire/ally alerts through doorways/corners too, matching JKDF2 sector propagation.
			if ( !hasLos && !closeAhead && aw.LevelJku < 2.5f )
				return false;

			brain.LookAtPosition( aw.Position );

			if ( investigateChance > 0f && !brain.Modes.HasFlag( SithAiMode.Moving ) && Game.Random.Float( 0f, 1f ) < investigateChance )
			{
				brain.Npc.Audio.PlayRandom( "curious", brain.Npc.EyePosition );
				brain.RequestMoveTo( aw.Position, 1.0f, stopDistance: 48f );
			}

			return false;
		}

		if ( evt is SithAiEvent.Damaged or SithAiEvent.Touched )
		{
			var src = data.SourceObject;
			if ( !src.IsValid() || src == brain.Npc.GameObject )
				return false;

			// Ignore friendly bump/damage.
			if ( brain.Npc.GetRelationship( src ).Disposition == Disposition.Friendly )
				return false;

			var srcPos = SithAiBrain.GetTargetAimPoint( src );
			brain.LookAtPosition( srcPos );

			if ( Time.Now - state.Param0 > 2.5f )
			{
				state.Param0 = Time.Now;
				if ( evt == SithAiEvent.Damaged )
				{
					if ( !brain.Npc.Audio.PlayRandom( "surprise", brain.Npc.EyePosition ) )
						brain.Npc.Audio.PlayRandom( "alert", brain.Npc.EyePosition );
				}
				else
				{
					brain.Npc.Audio.PlayRandom( "curious", brain.Npc.EyePosition );
				}
			}

			if ( stepDistJku > 0.05f && !brain.Modes.HasFlag( SithAiMode.Moving ) )
			{
				var dir = (src.WorldPosition - brain.Npc.WorldPosition).WithZ( 0f );
				if ( dir.LengthSquared > 1e-4f )
					brain.RequestMoveTo( brain.Npc.WorldPosition + dir.Normal * (stepDistJku * brain.UnitScale), 2.5f, src );
			}

			// OpenJKDF2: when damaged while searching, chance to immediately enter full combat (and always if facing or shot again).
			if ( evt == SithAiEvent.Damaged && brain.IsLiveTarget( src ) &&
				(Game.Random.Float( 0f, 1f ) < 0.35f || brain.HasLineOfSightToTarget( brain.Npc.EyePosition, srcPos, src )) )
			{
				brain.CombatTarget = src;
				brain.MoveTarget = src;
				brain.TargetLastKnownPos = srcPos;
				brain.TargetLastSeenTime = Time.Now;
				brain.MoveLastKnownPos = src.WorldPosition;
				brain.MoveLastSeenTime = Time.Now;

				SithAwarenessSystem.Emit( brain.Npc.Scene, SithAwarenessChannel.Noise, brain.Npc.EyePosition, src, 3.0f, brain.Npc.GameObject, 1.5f );
				brain.SetModes(
					SithAiMode.Active | SithAiMode.HasFireTarget | SithAiMode.HasDest | SithAiMode.Attacking,
					SithAiMode.Searching );
				return true;
			}
		}

		return false;
	}
}

/// <summary>
/// 3. PrimaryFire (10 retail args) — OpenJKDF2 sithAICmd.c:534.
/// p0=avgIntervalMs, p1=minDot, p2=maxDistJku, p3=error, p4=minDistJku,
/// p5=readyDelayMs, p6=leadChance, p7=altWeapChance, p8=extraBurstShots, p9=burstDelayMs.
/// </summary>
internal sealed class PrimaryFireInstinct : ISithInstinct
{
	public string Name => "PrimaryFire";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.ModeChanged;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float avgIntervalSec = MathF.Max( 0.2f, entry.GetArg( 0, 2000f ) / 1000f );
		float minDot = entry.GetArg( 1, 0.5f );
		float maxDistJku = entry.GetArg( 2, 5.0f );
		float error = entry.GetArg( 3, 0.2f );
		float minDistJku = entry.GetArg( 4, 0.0f );
		float readyDelaySec = entry.GetArg( 5, 300f ) / 1000f;
		float leadChance = entry.GetArg( 6, 0.0f );
		float altChance = entry.GetArg( 7, 0.0f );
		int extraBurst = Math.Max( 0, entry.GetIntArg( 8, 0 ) );
		float burstDelaySec = MathF.Max( 0.12f, entry.GetArg( 9, 500f ) / 1000f );

		if ( evt == SithAiEvent.ModeChanged )
		{
			if ( brain.Modes.HasFlag( SithAiMode.Active ) )
			{
				brain.Npc.Puppet.SetArmedMode( 1 );
				if ( !data.OldModes.HasFlag( SithAiMode.Active ) )
				{
					state.Param0 = extraBurst;
					state.NextUpdate = Time.Now + readyDelaySec;
				}
			}
			else
			{
				brain.Npc.Puppet.SetArmedMode( 0 );
			}
			return false;
		}

		// Check if target died -> celebrate victory and return to Searching.
		if ( !brain.IsLiveHostile( brain.CombatTarget ) )
		{
			if ( brain.Modes.HasFlag( SithAiMode.TargetVisible ) )
			{
				brain.Npc.Audio.PlayRandom( "victory", brain.Npc.EyePosition );
				brain.Npc.TriggerNetworkedAction( "victory", 1.2f, allowUpperOverlay: false );
			}

			brain.CombatTarget = null;
			brain.MoveTarget = null;
			brain.SetModes( SithAiMode.Searching, SithAiMode.TargetVisible | SithAiMode.Active | SithAiMode.HasFireTarget | SithAiMode.Attacking );
			return true;
		}

		if ( Time.Now < brain.SharedAttackCooldownUntil )
		{
			state.NextUpdate = brain.SharedAttackCooldownUntil;
			return false;
		}

		var sight = brain.EvaluateTargetSight();
		if ( sight == SithSightStatus.Visible )
		{
			float distJku = brain.LastTargetDistanceJku;
			var targetPos = SithAiBrain.GetTargetAimPoint( brain.CombatTarget );
			var targetVel = SithAiBrain.GetTargetVelocity( brain.CombatTarget );

			if ( distJku >= minDistJku && distJku <= maxDistJku )
			{
				var toTarget = (targetPos - brain.Npc.EyePosition).WithZ( 0f );
				float absRight = toTarget.LengthSquared > 1e-4f
					? MathF.Abs( Vector3.Dot( brain.Npc.WorldRotation.Right.WithZ( 0f ).Normal, toTarget.Normal ) )
					: 0f;
				float fwdDot = toTarget.LengthSquared > 1e-4f
					? Vector3.Dot( brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal, toTarget.Normal )
					: 1f;

				bool aligned = minDot <= -0.95f ||
					(fwdDot > 0f && absRight <= (1.0f - Math.Clamp( minDot, 0f, 0.98f )) + 0.08f);
				if ( aligned )
				{
					bool lead = leadChance > 0f && Game.Random.Float( 0f, 1f ) < leadChance;
					bool alt = altChance > 0f && brain.Npc.Weaponry.SecondaryWeapon is not null && Game.Random.Float( 0f, 1f ) < altChance;

					if ( brain.Npc.Weaponry.FireAtPosition( targetPos, targetVel, error, alt, lead, lobBallistic: false ) )
					{
						brain.SetModes( SithAiMode.TargetVisible );

						if ( state.Param0 > 0.5f )
						{
							state.Param0 -= 1f;
							state.NextUpdate = Time.Now + burstDelaySec;
						}
						else
						{
							state.Param0 = extraBurst;
							state.NextUpdate = Time.Now + avgIntervalSec * Game.Random.Float( 0.8f, 1.2f );
						}
						return false;
					}
				}
			}

			// Visible but not aligned yet: turn to lead target and retry quickly.
			brain.LookAtPosition( targetPos + targetVel * 0.35f );
			state.NextUpdate = Time.Now + 0.25f;
			return false;
		}

		if ( sight == SithSightStatus.OutOfFov )
		{
			brain.LookAtPosition( SithAiBrain.GetTargetAimPoint( brain.CombatTarget ) );
		}
		else if ( sight == SithSightStatus.Occluded )
		{
			brain.SetModes( SithAiMode.None, SithAiMode.TargetVisible );
		}

		state.NextUpdate = Time.Now + 0.25f;
		return false;
	}
}

/// <summary>4. BlindFire (p0=rateMs, p1=chance, p2=altWeap, p3=minDot, p4=minDist, p5=errorScale) — OpenJKDF2 sithAICmd.c:398.</summary>
internal sealed class BlindFireInstinct : ISithInstinct
{
	public string Name => "BlindFire";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.Fleeing | SithAiMode.TargetVisible;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float rateSec = MathF.Max( 0.3f, entry.GetArg( 0, 1500f ) / 1000f );
		float chance = entry.GetArg( 1, 0.5f );
		bool altWeap = entry.GetIntArg( 2, 0 ) != 0;
		float minDistJku = entry.GetArg( 4, 0.0f );
		float errorScale = entry.GetArg( 5, 0.2f );

		state.NextUpdate = Time.Now + rateSec;

		if ( !brain.CombatTarget.IsValid() || !brain.Npc.Weaponry.HasWeapon )
			return false;

		// Only blind-fire within 6 seconds of losing sight of the target.
		if ( Time.Now - brain.TargetLastSeenTime > 6f )
			return false;

		if ( Game.Random.Float( 0f, 1f ) >= chance )
			return false;

		var lkp = brain.TargetLastKnownPos;
		float distJku = brain.Npc.EyePosition.Distance( lkp ) / brain.UnitScale;
		if ( distJku < minDistJku || distJku > 10.0f )
			return false;

		if ( !brain.HasLineOfSightToPoint( brain.Npc.EyePosition, lkp ) )
			return false;

		brain.LookAtPosition( lkp );
		float scaledErr = Math.Clamp( errorScale / MathF.Max( 0.5f, distJku ), 0.05f, 0.45f );
		brain.Npc.Weaponry.FireAtPosition( lkp, Vector3.Zero, scaledErr, altWeap, leadTarget: false, lobBallistic: false, bypassAccuracy: true );
		return false;
	}
}

/// <summary>5. Follow (p0=minDist, p1=maxDist, p2=closeDist, p3=skipLos) — OpenJKDF2 sithAICmd.c:164.</summary>
internal sealed class FollowInstinct : ISithInstinct
{
	public string Name => "Follow";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.Fleeing;
	public SithAiEvent TriggerEvents => SithAiEvent.HitWall | SithAiEvent.HitCliff | SithAiEvent.GoalReached;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float minDistJku = entry.GetArg( 0, 0f );
		float maxDistJku = entry.GetArg( 1, 1.5f );
		float closeDistJku = entry.GetArg( 2, 0f );
		bool skipLos = entry.GetArg( 3, 0f ) != 0f;

		if ( evt == SithAiEvent.GoalReached )
		{
			// Reached last-known position while target still unseen -> search +/-45 deg for 0.7 JKU.
			if ( brain.Modes.HasFlag( SithAiMode.Active ) && state.Param0 > 0.5f )
			{
				state.Param0 = 0f;
				float yaw = Game.Random.Float( -45f, 45f );
				var dir = Rotation.FromYaw( yaw ) * brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal;
				brain.RequestMoveTo( brain.Npc.WorldPosition + dir * (0.7f * brain.UnitScale), 2.0f );
				return true;
			}
			return false;
		}

		if ( evt is SithAiEvent.HitWall or SithAiEvent.HitCliff )
		{
			if ( brain.Modes.HasFlag( SithAiMode.Active ) )
			{
				float sign = Game.Random.Float( 0f, 1f ) < 0.5f ? 45f : -45f;
				var steer = Rotation.FromYaw( sign ) * brain.CurrentMoveDirection.WithZ( 0f ).Normal;
				brain.RequestMoveTo( brain.Npc.WorldPosition + steer * (1.0f * brain.UnitScale), 1.5f, brain.CombatTarget );
				state.NextUpdate = Time.Now + 1.0f;
				return true;
			}
			return false;
		}

		bool isMeleePursuit = maxDistJku <= 0.25f;
		state.NextUpdate = Time.Now + (isMeleePursuit ? 0.5f : 1.0f);

		var target = brain.MoveTarget.IsValid() ? brain.MoveTarget : brain.CombatTarget;
		if ( !brain.IsLiveTarget( target ) )
			return false;

		var sight = brain.EvaluateMoveSight();
		if ( sight != SithSightStatus.Visible && sight != SithSightStatus.OutOfFov )
		{
			// LOS lost: rush toward last-known position at 2.0x speed.
			state.Param0 = 1f;
			brain.RequestMoveTo( brain.MoveLastKnownPos, 2.0f, stopDistance: 32f );
			return false;
		}

		state.Param0 = 0f;
		var targetPos = target.WorldPosition;
		brain.LookAtPosition( SithAiBrain.GetTargetAimPoint( target ) );

		var delta = (targetPos - brain.Npc.WorldPosition).WithZ( 0f );
		float distUnits = delta.Length;
		float distJku = distUnits / brain.UnitScale;

		if ( distJku > maxDistJku && distUnits > 1e-3f )
		{
			if ( isMeleePursuit )
			{
				float stopDist = Math.Clamp( maxDistJku * brain.UnitScale, 20f, 44f );
				brain.RequestMoveTo( targetPos, 2.0f, target, stopDistance: stopDist, respectLockout: false );
			}
			else
			{
				float moveDist = MathF.Max( 40f, (distJku - maxDistJku * 0.85f) * brain.UnitScale );
				var dest = brain.Npc.WorldPosition + (delta / distUnits) * moveDist;
				if ( skipLos || brain.HasLineOfSightToPoint( dest + Vector3.Up * 40f, SithAiBrain.GetTargetAimPoint( target ), target ) )
					brain.RequestMoveTo( dest, 1.5f, target );
				else
					brain.RequestMoveTo( targetPos, 1.5f, target, stopDistance: MathF.Max( 48f, maxDistJku * 0.6f * brain.UnitScale ) );
			}
		}
		else if ( minDistJku > 0.05f && distJku < minDistJku && distUnits > 1e-3f )
		{
			if ( closeDistJku > 0.001f )
			{
				// OpenJKDF2 Follow p2 > 0 (e.g. Rail Trooper 1.0, 2.0, 0.05): charge into close melee range!
				if ( distJku > closeDistJku + 0.04f )
				{
					float stopDist = MathF.Max( 24f, closeDistJku * brain.UnitScale );
					brain.RequestMoveTo( targetPos, 1.5f, target, stopDistance: stopDist );
				}
			}
			else
			{
				float backDist = MathF.Max( 48f, (minDistJku - distJku) * brain.UnitScale );
				var dest = brain.Npc.WorldPosition - (delta / distUnits) * backDist;
				brain.RequestMoveTo( dest, 1.5f, target );
			}
		}

		return false;
	}
}

/// <summary>6. CircleStrafe (p0=intervalMs, p1=arcDeg, p2=maxDistJku, p3=cooldownMs, p4=randomize) — OpenJKDF2 sithAICmd.c:317.</summary>
internal sealed class CircleStrafeInstinct : ISithInstinct
{
	public string Name => "CircleStrafe";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.Fleeing;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float intervalSec = MathF.Max( 1.0f, entry.GetArg( 0, 6000f ) / 1000f );
		float arcDeg = Math.Clamp( entry.GetArg( 1, 30f ), 10f, 90f );
		float maxDistJku = entry.GetArg( 2, 1.5f );
		float cooldownSec = MathF.Max( 0.5f, entry.GetArg( 3, 1000f ) / 1000f );
		bool randomize = entry.GetArg( 4, 0f ) != 0f;

		state.NextUpdate = Time.Now + intervalSec;

		if ( !brain.IsLiveTarget( brain.CombatTarget ) )
			return false;

		if ( brain.EvaluateTargetSight() != SithSightStatus.Visible )
			return false;

		if ( brain.LastTargetDistanceJku > maxDistJku )
			return false;

		if ( state.Param0 == 0f )
			state.Param0 = Game.Random.Float( 0f, 1f ) < 0.5f ? 1f : -1f;

		float sign = randomize ? (Game.Random.Float( 0f, 1f ) < 0.5f ? 1f : -1f) : state.Param0;
		float angle = randomize ? arcDeg * Game.Random.Float( 0.5f, 1.5f ) : arcDeg;

		var targetPos = brain.CombatTarget.WorldPosition;
		var fromTarget = (brain.Npc.WorldPosition - targetPos).WithZ( 0f );
		if ( fromTarget.LengthSquared < 16f )
			return false;

		var rotated = Rotation.FromYaw( sign * angle ) * fromTarget;
		var strafeDest = targetPos + rotated;
		strafeDest.z = brain.Npc.WorldPosition.z;

		// Ensure target still has LOS to the strafe destination and no cliff blocks us.
		if ( brain.CanWalkAt( strafeDest ) &&
			brain.HasLineOfSightToPoint( strafeDest + Vector3.Up * 40f, SithAiBrain.GetTargetAimPoint( brain.CombatTarget ), brain.CombatTarget ) )
		{
			if ( brain.RequestMoveTo( strafeDest, 0.5f, brain.CombatTarget, stopDistance: 24f ) )
				state.NextUpdate = Time.Now + cooldownSec + intervalSec * 0.5f;
		}
		else
		{
			state.Param0 = -state.Param0;
		}

		return false;
	}
}

/// <summary>7. OpenDoors — OpenJKDF2 sithAICmd.c:1057.</summary>
internal sealed class OpenDoorsInstinct : ISithInstinct
{
	public string Name => "OpenDoors";
	public SithAiMode UpdateModes => SithAiMode.Attacking | SithAiMode.Searching | SithAiMode.Fleeing;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		state.NextUpdate = Time.Now + 0.65f;
		if ( !brain.Modes.HasFlag( SithAiMode.Moving ) )
			return false;

		var from = brain.Npc.WorldPosition + Vector3.Up * 36f;
		float reach = brain.Npc.AgentRadius + 72f;
		var tr = brain.Npc.Scene.Trace.Ray( from, from + brain.CurrentMoveDirection * reach )
			.WithoutTags( "trigger", "noclip" )
			.IgnoreGameObjectHierarchy( brain.Npc.GameObject )
			.Run();

		if ( tr.Hit && tr.GameObject.IsValid() &&
			tr.GameObject.Components.GetInAncestorsOrSelf<SithDoor>() is { IsValid: true } door &&
			door.TryOpenByNpc( brain.Npc.GameObject ) )
		{
			brain.Npc.TriggerNetworkedAction( "activate", 0.3f );
		}

		return false;
	}
}

/// <summary>8. ReturnHome — OpenJKDF2 sithAICmd.c:1586.</summary>
internal sealed class ReturnHomeInstinct : ISithInstinct
{
	public string Name => "ReturnHome";
	public SithAiMode UpdateModes => SithAiMode.None;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.ModeChanged | SithAiEvent.GoalReached;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		if ( evt == SithAiEvent.ModeChanged )
		{
			if ( brain.Modes.HasFlag( SithAiMode.Searching ) && !data.OldModes.HasFlag( SithAiMode.Searching ) )
			{
				if ( brain.Npc.WorldPosition.Distance( brain.HomePosition ) > 48f )
					brain.RequestMoveTo( brain.HomePosition, 1.0f, stopDistance: 32f, respectLockout: false );
				else
					brain.LookInDirection( brain.HomeForward );
			}
			return false;
		}

		if ( evt == SithAiEvent.GoalReached && brain.Modes.HasFlag( SithAiMode.Searching ) )
		{
			if ( brain.Npc.WorldPosition.Distance( brain.HomePosition ) <= 72f )
				brain.LookInDirection( brain.HomeForward );
		}

		return false;
	}
}

/// <summary>9. Retreat (p0=hpPct, p1=failChance, p2=intervalMs, p3=maxRetreats) — OpenJKDF2 sithAICmd.c:1550.</summary>
internal sealed class RetreatInstinct : ISithInstinct
{
	public string Name => "Retreat";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.Fleeing;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float hpThreshold = entry.GetArg( 0, 0.5f );
		float failProb = entry.GetArg( 1, 0.25f );
		float intervalSec = MathF.Max( 0.5f, entry.GetArg( 2, 2000f ) / 1000f );
		int maxRetreats = entry.GetIntArg( 3, 0 );

		state.NextUpdate = Time.Now + intervalSec;

		if ( brain.Npc.MaxHealth <= 0f || (brain.Npc.Health / brain.Npc.MaxHealth) >= hpThreshold )
			return false;

		if ( Game.Random.Float( 0f, 1f ) < failProb )
		{
			state.Param0 += 1f;
			if ( maxRetreats > 0 && state.Param0 >= maxRetreats )
				state.Disabled = true;

			if ( !brain.Npc.Audio.PlayRandom( "flee", brain.Npc.EyePosition ) )
				brain.Npc.Audio.PlayRandom( "fear", brain.Npc.EyePosition );

			brain.FleeTarget = brain.CombatTarget;
			brain.SetModes( SithAiMode.Fleeing );
			return true;
		}

		if ( Game.Random.Float( 0f, 1f ) < 0.1f )
			brain.Npc.Audio.PlayRandom( "fear", brain.Npc.EyePosition );

		return false;
	}
}

/// <summary>10. Flee (p0=safeDistJku, p1=recheckMs, p2=maxDurationSec) — OpenJKDF2 sithAICmd.c:1138.</summary>
internal sealed class FleeInstinct : ISithInstinct
{
	public string Name => "Flee";
	public SithAiMode UpdateModes => SithAiMode.Fleeing;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents =>
		SithAiEvent.Damaged | SithAiEvent.Touched | SithAiEvent.ModeChanged | SithAiEvent.HitWall | SithAiEvent.HitCliff | SithAiEvent.GoalReached;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float safeDistJku = MathF.Max( 1.0f, entry.GetArg( 0, 2.5f ) );
		float recheckSec = MathF.Max( 1.0f, entry.GetArg( 1, 5000f ) / 1000f );
		float maxDurSec = entry.GetArg( 2, 10f );
		if ( maxDurSec <= 0f )
			maxDurSec = 10f;

		if ( !brain.Modes.HasFlag( SithAiMode.Fleeing ) )
			return false;

		if ( evt == SithAiEvent.ModeChanged )
		{
			if ( !data.OldModes.HasFlag( SithAiMode.Fleeing ) )
			{
				state.Param0 = Time.Now;
				brain.SetModes( SithAiMode.None, SithAiMode.Attacking );
				PickFleeDestination( brain, safeDistJku, bounceOffObstacle: false );
				state.NextUpdate = Time.Now + recheckSec;
				return true;
			}
			return false;
		}

		if ( evt is SithAiEvent.HitWall or SithAiEvent.HitCliff or SithAiEvent.Touched or SithAiEvent.Damaged )
		{
			PickFleeDestination( brain, safeDistJku, bounceOffObstacle: true );
			return true;
		}

		if ( evt == SithAiEvent.GoalReached )
		{
			if ( !CheckShouldKeepFleeing( brain, state, safeDistJku, maxDurSec ) )
				return true;

			PickFleeDestination( brain, safeDistJku, bounceOffObstacle: false );
			return true;
		}

		// Periodic poll.
		state.NextUpdate = Time.Now + recheckSec;
		if ( !CheckShouldKeepFleeing( brain, state, safeDistJku, maxDurSec ) )
			return true;

		PickFleeDestination( brain, safeDistJku, bounceOffObstacle: false );
		return false;
	}

	private static bool CheckShouldKeepFleeing( SithAiBrain brain, SithInstinctState state, float safeDistJku, float maxDurSec )
	{
		var threat = brain.FleeTarget.IsValid() ? brain.FleeTarget : brain.CombatTarget;
		bool timedOut = (Time.Now - state.Param0) >= maxDurSec;
		bool escaped = !brain.IsLiveTarget( threat ) ||
			brain.CheckSight( threat, safeDistJku, applyStealth: false, out _ ) != SithSightStatus.Visible;

		if ( timedOut || escaped )
		{
			if ( threat.IsValid() )
				brain.LookAtPosition( SithAiBrain.GetTargetAimPoint( threat ) );

			brain.SetModes( SithAiMode.Searching, SithAiMode.Fleeing | SithAiMode.Active | SithAiMode.Attacking | SithAiMode.TargetVisible );
			return false;
		}

		return true;
	}

	private static void PickFleeDestination( SithAiBrain brain, float safeDistJku, bool bounceOffObstacle )
	{
		Vector3 dir;
		var threat = brain.FleeTarget.IsValid() ? brain.FleeTarget : brain.CombatTarget;

		if ( bounceOffObstacle )
		{
			float turn = Game.Random.Float( 0f, 1f ) < 0.5f ? 90f : -90f;
			dir = Rotation.FromYaw( turn ) * brain.CurrentMoveDirection.WithZ( 0f ).Normal;
		}
		else if ( threat.IsValid() )
		{
			var away = (brain.Npc.WorldPosition - threat.WorldPosition).WithZ( 0f );
			var baseDir = away.LengthSquared > 1e-4f ? away.Normal : -brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal;
			dir = Rotation.FromYaw( Game.Random.Float( -75f, 75f ) ) * baseDir;
		}
		else
		{
			dir = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) * Vector3.Forward;
		}

		var dest = brain.Npc.WorldPosition + dir.Normal * (safeDistJku * brain.UnitScale);
		brain.RequestMoveTo( dest, 2.5f, faceTarget: null, stopDistance: 32f, respectLockout: false );
	}
}

/// <summary>11. Dodge (p0=grenadeDodgeDistJku, p1=hitOrBoltDodgeDistJku) — OpenJKDF2 sithAICmd.c:1285.</summary>
internal sealed class DodgeInstinct : ISithInstinct
{
	public string Name => "Dodge";
	public SithAiMode UpdateModes => SithAiMode.None;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.Damaged | SithAiEvent.Sound | SithAiEvent.Targeted;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float grenadeDistJku = entry.GetArg( 0, 0.1f );
		float dodgeDistJku = entry.GetArg( 1, 0.1f );

		if ( evt == SithAiEvent.Damaged && dodgeDistJku > 0.01f && !brain.Modes.HasFlag( SithAiMode.Moving ) && data.SourceObject.IsValid() )
		{
			var away = (brain.Npc.WorldPosition - data.SourceObject.WorldPosition).WithZ( 0f );
			if ( away.LengthSquared > 1e-4f )
			{
				float distUnits = MathF.Max( 64f, dodgeDistJku * brain.UnitScale );
				if ( brain.RequestMoveTo( brain.Npc.WorldPosition + away.Normal * distUnits, 2.5f, brain.CombatTarget, respectLockout: false ) )
				{
					brain.LockMovementFor( 1.0f );
					return true;
				}
			}
			return false;
		}

		if ( evt == SithAiEvent.Sound && brain.Modes.HasFlag( SithAiMode.Active ) && grenadeDistJku > 0.01f &&
			data.Awareness is { Channel: SithAwarenessChannel.ActiveThreat } aw )
		{
			float distJku = brain.Npc.WorldPosition.Distance( aw.Position ) / brain.UnitScale;
			if ( distJku <= 1.2f )
			{
				var away = (brain.Npc.WorldPosition - aw.Position).WithZ( 0f );
				var dir = away.LengthSquared > 1e-4f ? away.Normal : -brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal;
				float fleeUnits = MathF.Max( 140f, grenadeDistJku * brain.UnitScale );
				if ( brain.RequestMoveTo( brain.Npc.WorldPosition + dir * fleeUnits, 2.5f, respectLockout: false ) )
				{
					brain.Npc.Audio.PlayRandom( "curious", brain.Npc.EyePosition );
					brain.LockMovementFor( 1.0f );
					return true;
				}
			}
			return false;
		}

		if ( evt == SithAiEvent.Targeted && brain.Modes.HasFlag( SithAiMode.Active ) && dodgeDistJku > 0.01f )
		{
			if ( Time.Now < state.NextUpdate )
				return false;

			state.NextUpdate = Time.Now + 1.2f;
			var incomingDir = data.Direction.WithZ( 0f );
			if ( incomingDir.LengthSquared < 1e-4f )
				return false;

			float angle = (Game.Random.Float( 0f, 1f ) < 0.5f ? 1f : -1f) * Game.Random.Float( 55f, 95f );
			var sidestep = Rotation.FromYaw( angle ) * (-incomingDir.Normal);
			float stepUnits = MathF.Max( 72f, dodgeDistJku * brain.UnitScale );

			if ( brain.RequestMoveTo( brain.Npc.WorldPosition + sidestep * stepUnits, 2.5f, brain.CombatTarget, respectLockout: false ) )
			{
				brain.LockMovementFor( 0.85f );
				return true;
			}
		}

		return false;
	}
}

/// <summary>12. Talk (p0=intervalMs, p1=chance) — OpenJKDF2 sithAICmd.c:1611.</summary>
internal sealed class TalkInstinct : ISithInstinct
{
	public string Name => "Talk";
	public SithAiMode UpdateModes => SithAiMode.Active | SithAiMode.Searching | SithAiMode.Attacking | SithAiMode.Fleeing;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float intervalSec = MathF.Max( 2.0f, entry.GetArg( 0, 10000f ) / 1000f );
		float chance = entry.GetArg( 1, 0.1f );
		state.NextUpdate = Time.Now + intervalSec;

		if ( Game.Random.Float( 0f, 1f ) >= chance )
			return false;

		if ( !brain.Modes.HasFlag( SithAiMode.Active ) )
		{
			// Occasional idle chatter when standing guard in Searching mode.
			if ( brain.Modes.HasFlag( SithAiMode.Searching ) && Game.Random.Float( 0f, 1f ) < 0.35f )
				brain.Npc.Audio.PlayRandom( "idle", brain.Npc.EyePosition );
			return false;
		}

		float hpPct = brain.Npc.MaxHealth > 0f ? brain.Npc.Health / brain.Npc.MaxHealth : 1f;
		string soundEvent;
		if ( brain.Modes.HasFlag( SithAiMode.Fleeing ) )
			soundEvent = hpPct > 0.5f ? "gloat" : "fear";
		else if ( brain.Modes.HasFlag( SithAiMode.TargetVisible ) )
			soundEvent = hpPct < 0.25f ? "fear" : "boast";
		else
			soundEvent = hpPct >= 0.5f ? "happy" : "search";

		brain.Npc.Audio.PlayRandom( soundEvent, brain.Npc.EyePosition );
		return false;
	}
}

/// <summary>13. Roam (p0=intervalMs, p1=radiusJku; &gt;0 around home, &lt;0 around current pos) — OpenJKDF2 sithAICmd.c:1389.</summary>
internal sealed class RoamInstinct : ISithInstinct
{
	public string Name => "Roam";
	public SithAiMode UpdateModes => SithAiMode.Searching;
	public SithAiMode UpdateBlockModes => SithAiMode.Attacking | SithAiMode.Fleeing;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float intervalSec = MathF.Max( 1.5f, entry.GetArg( 0, 3000f ) / 1000f );
		float radiusJku = entry.GetArg( 1, 1.5f );
		state.NextUpdate = Time.Now + intervalSec * Game.Random.Float( 0.8f, 1.3f );

		var anchor = radiusJku >= 0f ? brain.HomePosition : brain.Npc.WorldPosition;
		float radUnits = MathF.Abs( radiusJku ) * brain.UnitScale;
		var dir = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) * Vector3.Forward;
		var dest = anchor + dir * Game.Random.Float( 48f, MathF.Max( 64f, radUnits ) );

		brain.RequestMoveTo( dest, 1.0f, stopDistance: 32f );
		return false;
	}
}

/// <summary>14. Crouch (p0=intervalMs) — OpenJKDF2 sithAICmd.c:373 (stcrouch.ai).</summary>
internal sealed class CrouchInstinct : ISithInstinct
{
	public string Name => "Crouch";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.ModeChanged;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float intervalSec = MathF.Max( 0.5f, entry.GetArg( 0, 2000f ) / 1000f );
		state.NextUpdate = Time.Now + intervalSec;

		brain.IsCrouching = !brain.Modes.HasFlag( SithAiMode.Moving ) &&
			brain.Modes.HasFlag( SithAiMode.Attacking ) &&
			brain.Modes.HasFlag( SithAiMode.TargetVisible );
		return false;
	}
}

/// <summary>RandomTurn (p0=intervalMs, p1=minClearDistJku) — OpenJKDF2 sithAICmd.c:1359.</summary>
internal sealed class RandomTurnInstinct : ISithInstinct
{
	public string Name => "RandomTurn";
	public SithAiMode UpdateModes => SithAiMode.Searching;
	public SithAiMode UpdateBlockModes => SithAiMode.Attacking | SithAiMode.Fleeing;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float intervalSec = MathF.Max( 1.5f, entry.GetArg( 0, 5000f ) / 1000f );
		float clearDist = MathF.Max( 0.5f, entry.GetArg( 1, 1.0f ) ) * brain.UnitScale;
		state.NextUpdate = Time.Now + intervalSec;

		var dir = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) * Vector3.Forward;
		if ( brain.HasLineOfSightToPoint( brain.Npc.EyePosition, brain.Npc.EyePosition + dir * clearDist ) )
			brain.LookInDirection( dir );
		return false;
	}
}

/// <summary>Withdraw (p0=recheckMs, p1=distJku) — OpenJKDF2 sithAICmd.c:1218 tactical fighting retreat (Commando &amp; Dark Jedi).</summary>
internal sealed class WithdrawInstinct : ISithInstinct
{
	public string Name => "Withdraw";
	public SithAiMode UpdateModes => SithAiMode.Fleeing;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents =>
		SithAiEvent.Damaged | SithAiEvent.Touched | SithAiEvent.ModeChanged | SithAiEvent.HitWall | SithAiEvent.HitCliff | SithAiEvent.GoalReached;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		if ( !brain.Modes.HasFlag( SithAiMode.Fleeing ) )
			return false;

		float recheckSec = MathF.Max( 1.0f, entry.GetArg( 0, 5000f ) / 1000f );
		float distJku = MathF.Max( 1.0f, entry.GetArg( 1, 1.5f ) );

		if ( evt == SithAiEvent.ModeChanged )
		{
			if ( !data.OldModes.HasFlag( SithAiMode.Fleeing ) )
			{
				state.Param0 = Time.Now;
				// Unlike Flee, Withdraw keeps Attacking set and keeps facing the threat while backing away!
				PickWithdrawDestination( brain, distJku, bounceOffObstacle: false );
				state.NextUpdate = Time.Now + recheckSec;
				return true;
			}
			return false;
		}

		var threat = brain.FleeTarget.IsValid() ? brain.FleeTarget : brain.CombatTarget;
		if ( !brain.IsLiveTarget( threat ) )
		{
			brain.SetModes( SithAiMode.Searching, SithAiMode.Fleeing | SithAiMode.Active | SithAiMode.Attacking | SithAiMode.TargetVisible );
			return true;
		}

		if ( evt is SithAiEvent.HitWall or SithAiEvent.HitCliff )
		{
			PickWithdrawDestination( brain, distJku, bounceOffObstacle: true );
			return true;
		}

		if ( evt == SithAiEvent.GoalReached )
		{
			// If out of sight, return to Searching; otherwise re-engage cleanly if withdraw window elapsed.
			if ( brain.CheckSight( threat, brain.Npc.EffectiveSightRange / brain.UnitScale, false, out _ ) != SithSightStatus.Visible )
			{
				brain.SetModes( SithAiMode.Searching, SithAiMode.Fleeing | SithAiMode.Active | SithAiMode.Attacking | SithAiMode.TargetVisible );
				return true;
			}

			if ( (Time.Now - state.Param0) >= recheckSec * 0.8f )
			{
				brain.SetModes( SithAiMode.None, SithAiMode.Fleeing );
				return true;
			}

			PickWithdrawDestination( brain, distJku, bounceOffObstacle: false );
			return true;
		}

		if ( evt == SithAiEvent.None )
		{
			state.NextUpdate = Time.Now + recheckSec;
			if ( brain.CheckSight( threat, brain.Npc.EffectiveSightRange / brain.UnitScale, false, out _ ) != SithSightStatus.Visible )
			{
				brain.SetModes( SithAiMode.Searching, SithAiMode.Fleeing | SithAiMode.Active | SithAiMode.Attacking | SithAiMode.TargetVisible );
				return true;
			}

			// Tactical withdrawal completes after recheck period so Commandos return to fighting.
			if ( (Time.Now - state.Param0) >= recheckSec )
			{
				brain.SetModes( SithAiMode.None, SithAiMode.Fleeing );
				return true;
			}

			PickWithdrawDestination( brain, distJku, bounceOffObstacle: false );
		}

		return false;
	}

	private static void PickWithdrawDestination( SithAiBrain brain, float distJku, bool bounceOffObstacle )
	{
		var threat = brain.FleeTarget.IsValid() ? brain.FleeTarget : brain.CombatTarget;
		Vector3 dir;
		if ( bounceOffObstacle )
		{
			float turn = Game.Random.Float( 0f, 1f ) < 0.5f ? 90f : -90f;
			dir = Rotation.FromYaw( turn ) * brain.CurrentMoveDirection.WithZ( 0f ).Normal;
		}
		else if ( threat.IsValid() )
		{
			var away = (brain.Npc.WorldPosition - threat.WorldPosition).WithZ( 0f );
			var baseDir = away.LengthSquared > 1e-4f ? away.Normal : -brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal;
			dir = Rotation.FromYaw( Game.Random.Float( -75f, 75f ) ) * baseDir;
		}
		else
		{
			dir = -brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal;
		}

		brain.RequestMoveTo( brain.Npc.WorldPosition + dir.Normal * (distJku * brain.UnitScale), 1.5f, threat, stopDistance: 28f, respectLockout: false );
	}
}

/// <summary>HitAndRun (p0=combatMs, p1=withdrawMs) — OpenJKDF2 sithAICmd.c:1507.</summary>
internal sealed class HitAndRunInstinct : ISithInstinct
{
	public string Name => "HitAndRun";
	public SithAiMode UpdateModes => SithAiMode.Fleeing | SithAiMode.TargetVisible;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float combatSec = MathF.Max( 1.0f, entry.GetArg( 0, 5000f ) / 1000f );
		float withdrawSec = MathF.Max( 1.0f, entry.GetArg( 1, 3000f ) / 1000f );

		if ( brain.Modes.HasFlag( SithAiMode.Fleeing ) )
		{
			state.Param0 = 0f;
			brain.SetModes( SithAiMode.None, SithAiMode.Fleeing );
			state.NextUpdate = Time.Now + 1.0f;
			return true;
		}

		state.Param0 += 1.0f;
		state.NextUpdate = Time.Now + 1.0f;
		if ( state.Param0 >= combatSec )
		{
			state.Param0 = 0f;
			brain.FleeTarget = brain.CombatTarget;
			brain.SetModes( SithAiMode.Fleeing );
			state.NextUpdate = Time.Now + withdrawSec;
			return true;
		}

		return false;
	}
}

/// <summary>SenseDanger (p0=minDangerLevel, p1=fleeOnSight) — OpenJKDF2 sithAICmd.c:1427.</summary>
internal sealed class SenseDangerInstinct : ISithInstinct
{
	public string Name => "SenseDanger";
	public SithAiMode UpdateModes => SithAiMode.Searching;
	public SithAiMode UpdateBlockModes => SithAiMode.Fleeing;
	public SithAiEvent TriggerEvents => SithAiEvent.Damaged | SithAiEvent.Sound | SithAiEvent.Touched;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		if ( !brain.Modes.HasFlag( SithAiMode.Searching ) || brain.Modes.HasFlag( SithAiMode.Fleeing ) )
			return false;

		float minDanger = entry.GetArg( 0, 0.5f );
		bool fleeOnSight = entry.GetArg( 1, 0f ) != 0f;

		if ( evt == SithAiEvent.Damaged && data.SourceObject.IsValid() )
		{
			brain.Npc.Audio.PlayRandom( "surprise", brain.Npc.EyePosition );
			SithAwarenessSystem.Emit( brain.Npc.Scene, SithAwarenessChannel.CombatDanger, brain.Npc.EyePosition, data.SourceObject, 4.0f, brain.Npc.GameObject, 1.5f );
			brain.ForceFleeFrom( data.SourceObject );
			return true;
		}

		if ( evt == SithAiEvent.Touched && data.SourceObject.IsValid() )
		{
			// Retail actor_go.cog / actor_r2.cog / actor_c3po.cog touched chatter.
			if ( !brain.Npc.Audio.PlayRandom( "curious", brain.Npc.EyePosition ) )
				brain.Npc.Audio.PlayRandom( "idle", brain.Npc.EyePosition );
			return false;
		}

		if ( evt == SithAiEvent.Sound && data.Awareness is { Channel: SithAwarenessChannel.CombatDanger } aw && aw.LevelJku > minDanger )
		{
			var threat = aw.Source.IsValid() ? aw.Source : aw.Emitter;
			if ( threat.IsValid() && threat != brain.Npc.GameObject )
			{
				brain.Npc.Audio.PlayRandom( "fear", brain.Npc.EyePosition );
				SithAwarenessSystem.Emit( brain.Npc.Scene, SithAwarenessChannel.CombatDanger, brain.Npc.EyePosition, threat, 4.0f, brain.Npc.GameObject, 1.5f );
				brain.ForceFleeFrom( threat );
				return true;
			}
		}

		if ( evt == SithAiEvent.None && fleeOnSight )
		{
			state.NextUpdate = Time.Now + 1.0f;
			var threat = brain.FindNearestPlayerOrHostile();
			if ( threat.IsValid() && brain.CheckSight( threat, brain.Npc.EffectiveSightRange / brain.UnitScale, false, out _ ) == SithSightStatus.Visible )
			{
				brain.Npc.Audio.PlayRandom( "fear", brain.Npc.EyePosition );
				SithAwarenessSystem.Emit( brain.Npc.Scene, SithAwarenessChannel.CombatDanger, brain.Npc.EyePosition, threat, 3.0f, brain.Npc.GameObject, 1.5f );
				brain.ForceFleeFrom( threat );
				return true;
			}
		}

		return false;
	}
}

/// <summary>Jump (p0=cooldownMs, p1=maxUpJku, p2=maxGapJku) — OpenJKDF2 sithAICmd.c:1072 (Commando &amp; Dark Jedi).</summary>
internal sealed class JumpInstinct : ISithInstinct
{
	public string Name => "Jump";
	public SithAiMode UpdateModes => SithAiMode.None;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.Touched | SithAiEvent.HitWall | SithAiEvent.HitCliff;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float cooldownSec = MathF.Max( 1.0f, entry.GetArg( 0, 4000f ) / 1000f );
		float maxUpJku = entry.GetArg( 1, 0.3f );
		float maxGapJku = entry.GetArg( 2, 0.3f );

		if ( Time.Now < state.NextUpdate || brain.Npc.IsAirborne || !brain.Modes.HasFlag( SithAiMode.Active ) )
			return false;

		Vector3 landing = default;
		bool canJump;
		if ( evt == SithAiEvent.HitCliff )
			canJump = maxGapJku > 0.05f && brain.ProbeJumpGap( maxGapJku, out landing );
		else
			canJump = maxUpJku > 0.05f && brain.ProbeJumpUp( maxUpJku, out landing );

		if ( !canJump )
			return false;

		state.NextUpdate = Time.Now + cooldownSec;

		// Compute parabolic launch velocity to reach landing point cleanly.
		var delta = landing - brain.Npc.WorldPosition;
		var horiz = delta.WithZ( 0f );
		float horizDist = horiz.Length;
		float gravity = MathF.Abs( brain.Npc.Scene?.PhysicsWorld?.Gravity.z ?? 800f );
		float flightTime = Math.Clamp( horizDist / 240f, 0.42f, 0.85f );
		float vz = Math.Clamp( (delta.z + 0.5f * gravity * flightTime * flightTime) / flightTime + 45f, 260f, 520f );
		var vHoriz = horizDist > 4f ? (horiz / horizDist) * Math.Clamp( horizDist / flightTime, 120f, 340f ) : Vector3.Zero;
		var launchVel = vHoriz + Vector3.Up * vz;

		bool hasJumpAnim = brain.Npc.Puppet.HasSubmode( brain.Npc.Puppet.ArmedMode, "jump" );
		bool waitMarker = hasJumpAnim && (brain.Npc.Puppet.HasDelayedMarker( "jump", 11 ) || brain.Npc.Puppet.HasDelayedMarker( "jump", 12 ));

		brain.QueueJump( launchVel, waitMarker );
		if ( hasJumpAnim )
			brain.Npc.TriggerNetworkedAction( "jump", 0.45f, allowUpperOverlay: false );
		brain.Npc.Audio.PlayRandom( "jump", brain.Npc.WorldPosition );
		brain.LockMovementFor( 1.6f );
		return true;
	}
}

/// <summary>LobFire (p0=rateMs, p1=minDot, p2=minDistJku, p3=maxDistJku, p4=error, p5=altChance) — OpenJKDF2 sithAICmd.c:481.</summary>
internal sealed class LobFireInstinct : ISithInstinct
{
	public string Name => "LobFire";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.ModeChanged;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float rateSec = MathF.Max( 0.8f, entry.GetArg( 0, 2000f ) / 1000f );
		float minDot = entry.GetArg( 1, 0.8f );
		float minDistJku = entry.GetArg( 2, 0.5f );
		float maxDistJku = entry.GetArg( 3, 4.0f );
		float error = entry.GetArg( 4, 0.2f );
		float altChance = entry.GetArg( 5, 0f );

		if ( evt == SithAiEvent.ModeChanged )
		{
			brain.Npc.Puppet.SetArmedMode( brain.Modes.HasFlag( SithAiMode.Active ) ? 1 : 0 );
			state.NextUpdate = Time.Now + 1.0f;
			return false;
		}

		if ( !brain.IsLiveHostile( brain.CombatTarget ) )
		{
			if ( brain.Modes.HasFlag( SithAiMode.TargetVisible ) )
			{
				brain.Npc.Audio.PlayRandom( "victory", brain.Npc.EyePosition );
				if ( brain.Npc.Puppet.HasSubmode( brain.Npc.Puppet.ArmedMode, "victory" ) )
					brain.Npc.TriggerNetworkedAction( "victory", 0.8f, allowUpperOverlay: false );
			}

			brain.CombatTarget = null;
			brain.SetModes( SithAiMode.Searching, SithAiMode.TargetVisible | SithAiMode.Active | SithAiMode.Attacking );
			return true;
		}

		if ( Time.Now < brain.SharedAttackCooldownUntil )
		{
			state.NextUpdate = brain.SharedAttackCooldownUntil;
			return false;
		}

		var aim = SithAiBrain.GetTargetAimPoint( brain.CombatTarget );
		if ( brain.EvaluateTargetSight() == SithSightStatus.Visible &&
			brain.LastTargetDistanceJku >= minDistJku && brain.LastTargetDistanceJku <= maxDistJku )
		{
			var toTarget = (aim - brain.Npc.EyePosition).WithZ( 0f );
			float absRight = toTarget.LengthSquared > 1e-4f
				? MathF.Abs( Vector3.Dot( brain.Npc.WorldRotation.Right.WithZ( 0f ).Normal, toTarget.Normal ) )
				: 0f;
			float fwdDot = toTarget.LengthSquared > 1e-4f
				? Vector3.Dot( brain.Npc.WorldRotation.Forward.WithZ( 0f ).Normal, toTarget.Normal )
				: 1f;

			if ( fwdDot > 0f && absRight <= (1.0f - Math.Clamp( minDot, 0f, 0.98f )) + 0.08f )
			{
				bool alt = altChance > 0f && brain.Npc.Weaponry.SecondaryWeapon is not null && Game.Random.Float( 0f, 1f ) < altChance;
				brain.LookAtPosition( aim );
				if ( brain.Npc.Weaponry.FireAtPosition( aim, Vector3.Zero, error, alt, leadTarget: false, lobBallistic: !alt ) )
				{
					brain.SetModes( SithAiMode.TargetVisible );
					state.NextUpdate = Time.Now + rateSec;
					brain.SharedAttackCooldownUntil = state.NextUpdate;
					return false;
				}
			}
		}

		brain.LookAtPosition( aim );
		brain.SetModes( SithAiMode.TargetVisible );
		state.NextUpdate = Time.Now + 0.5f;
		return false;
	}
}

/// <summary>SaberFighting (p0=blockChance, [p1=range, p2=dmg, p3=durMs] x N) — OpenJKDF2 jkAI.c:jkAI_SaberFighting.</summary>
internal sealed class SaberFightingInstinct : ISithInstinct
{
	public string Name => "SaberFighting";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.ModeChanged;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		if ( evt == SithAiEvent.ModeChanged )
		{
			if ( brain.Modes.HasFlag( SithAiMode.Attacking ) )
			{
				brain.Npc.Puppet.SetArmedMode( 2 );
				brain.Npc.DarkJedi?.SetIgnited( true );
				brain.IsBlockingSaber = true;
			}
			return false;
		}

		brain.Npc.Puppet.SetArmedMode( 2 );
		brain.Npc.DarkJedi?.SetIgnited( true );

		if ( !brain.IsLiveHostile( brain.CombatTarget ) )
		{
			if ( brain.Modes.HasFlag( SithAiMode.TargetVisible ) )
			{
				brain.Npc.Audio.PlayRandom( "victory", brain.Npc.EyePosition );
				if ( brain.Npc.Puppet.HasSubmode( brain.Npc.Puppet.ArmedMode, "victory" ) )
					brain.Npc.TriggerNetworkedAction( "victory", 0.8f, allowUpperOverlay: false );
			}

			brain.IsBlockingSaber = false;
			brain.CombatTarget = null;
			brain.SetModes( SithAiMode.Searching, SithAiMode.TargetVisible | SithAiMode.Active | SithAiMode.Attacking );
			return true;
		}

		if ( Time.Now < brain.SharedAttackCooldownUntil )
		{
			state.NextUpdate = brain.SharedAttackCooldownUntil;
			return false;
		}

		float blockChance = Math.Clamp( entry.GetArg( 0, 0.35f ), 0f, 0.9f );
		var sight = brain.EvaluateTargetSight();
		float distJku = brain.LastTargetDistanceJku;

		if ( sight != SithSightStatus.Visible )
		{
			brain.IsBlockingSaber = true;
			state.NextUpdate = Time.Now + 0.35f;
			return false;
		}

		int eligible = 0;
		for ( int k = 0; k < 4; k++ )
		{
			float range = entry.GetArg( 1 + k * 3, 0f );
			if ( range > 0f && distJku <= MathF.Max( range, 0.25f ) )
				eligible++;
			else if ( range <= 0f )
				break;
		}

		if ( eligible == 0 || Game.Random.Float( 0f, 1f ) < blockChance )
		{
			brain.IsBlockingSaber = true;
			brain.LookAtPosition( SithAiBrain.GetTargetAimPoint( brain.CombatTarget ) );
			state.NextUpdate = Time.Now + 0.45f;
			return false;
		}

		int pick = Game.Random.Int( 0, eligible - 1 );
		float dmg = MathF.Max( 15f, entry.GetArg( 2 + pick * 3, 25f ) );
		float durSec = Math.Clamp( entry.GetArg( 3 + pick * 3, 950f ) / 1000f, 0.35f, 2.5f );

		brain.IsBlockingSaber = false;
		brain.SetModes( SithAiMode.TargetVisible );
		brain.LookAtPosition( SithAiBrain.GetTargetAimPoint( brain.CombatTarget ) );

		string clip = (pick % 3) switch
		{
			1 => brain.Npc.Puppet.HasSubmode( brain.Npc.Puppet.ArmedMode, "fire2" ) ? "fire2" : "fire",
			2 => brain.Npc.Puppet.HasSubmode( brain.Npc.Puppet.ArmedMode, "fire3" ) ? "fire3" : "fire",
			_ => "fire"
		};

		if ( brain.Npc.DarkJedi is not null )
			brain.Npc.DarkJedi.BeginSwing( clip, dmg, durSec );
		else
			brain.Npc.PerformDarkJediSaberStrike( brain.CombatTarget, pick, dmg );

		state.NextUpdate = Time.Now + durSec;
		brain.SharedAttackCooldownUntil = state.NextUpdate;
		return false;
	}
}

/// <summary>
/// ForcePowers (p0=pollMs, p1/p2=pow1[min,max], p3/p4=pow2[min,max], p5/p6=pow3[min,max],
/// p7/p8/p9=cumulativeProbs, p10/p11/p12=rechargeMs) — OpenJKDF2 jkAI.c:jkAI_ForcePowers.
/// </summary>
internal sealed class ForcePowersInstinct : ISithInstinct
{
	public string Name => "ForcePowers";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float pollSec = MathF.Max( 0.8f, entry.GetArg( 0, 4000f ) / 1000f );
		state.NextUpdate = Time.Now + pollSec;

		if ( brain.EvaluateTargetSight() != SithSightStatus.Visible || !brain.CombatTarget.IsValid() )
			return false;

		float distJku = brain.LastTargetDistanceJku;
		float roll = Game.Random.Float( 0f, 1f );

		int chosen = 0;
		float p7 = entry.GetArg( 7, 0f );
		float p8 = entry.GetArg( 8, 0f );
		float p9 = entry.GetArg( 9, 0f );

		if ( p7 > 0f && roll < p7 && distJku >= entry.GetArg( 1, 0f ) && distJku <= entry.GetArg( 2, 0f ) )
			chosen = 1;
		else if ( p8 > 0f && roll < p8 && distJku >= entry.GetArg( 3, 0f ) && distJku <= entry.GetArg( 4, 0f ) )
			chosen = 2;
		else if ( p9 > 0f && roll < p9 && distJku >= entry.GetArg( 5, 0f ) && distJku <= entry.GetArg( 6, 0f ) )
			chosen = 3;

		if ( chosen > 0 && brain.Npc.DarkJedi is not null )
		{
			brain.LookAtPosition( SithAiBrain.GetTargetAimPoint( brain.CombatTarget ) );
			if ( brain.Npc.DarkJedi.ExecuteForcePower( chosen, brain.CombatTarget ) )
			{
				float rechargeSec = Math.Clamp( entry.GetArg( 9 + chosen, 5000f ) / 1000f, 1.0f, 20f );
				state.NextUpdate = Time.Now + rechargeSec;
			}
		}

		return false;
	}
}

/// <summary>
/// SpecialAttack (p0=pollMs, p1=chance, p2=minDistJku, p3=maxDistJku, p4=durMs, p5=submode, p7=dmg, p8=cooldownMs)
/// — OpenJKDF2 jkAI.c:jkAI_SpecialAttack (Yun flip, Maw flying rush, Pic swipe, Sariss lunge).
/// </summary>
internal sealed class SpecialAttackInstinct : ISithInstinct
{
	public string Name => "SpecialAttack";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		float pollSec = MathF.Max( 0.8f, entry.GetArg( 0, 3000f ) / 1000f );
		float chance = Math.Clamp( entry.GetArg( 1, 0.5f ), 0f, 1f );
		float minDistJku = entry.GetArg( 2, 0.5f );
		float maxDistJku = entry.GetArg( 3, 2.0f );
		float durSec = Math.Clamp( entry.GetArg( 4, 1500f ) / 1000f, 0.5f, 3.5f );
		float dmg = MathF.Max( 20f, entry.GetArg( 7, 35f ) );
		float cooldownSec = MathF.Max( 1.5f, entry.GetArg( 8, 5000f ) / 1000f );

		state.NextUpdate = Time.Now + pollSec;

		if ( Time.Now < brain.SharedAttackCooldownUntil || !brain.IsLiveHostile( brain.CombatTarget ) )
			return false;

		if ( Game.Random.Float( 0f, 1f ) > chance )
			return false;

		if ( brain.EvaluateTargetSight() != SithSightStatus.Visible )
			return false;

		float distJku = brain.LastTargetDistanceJku;
		if ( distJku < minDistJku || distJku > maxDistJku )
			return false;

		var aimPos = SithAiBrain.GetTargetAimPoint( brain.CombatTarget );
		brain.LookAtPosition( aimPos );
		brain.Npc.Audio.PlayRandom( "reserved1", brain.Npc.EyePosition );
		brain.IsBlockingSaber = false;

		// Queue lunge velocity toward target (launched on .KEY marker 12 in YUflip/MAcharge, or immediately).
		var toTarget = (brain.CombatTarget.WorldPosition - brain.Npc.WorldPosition).WithZ( 0f );
		var lungeDir = toTarget.LengthSquared > 1e-4f ? toTarget.Normal : brain.Npc.WorldRotation.Forward;
		float lungeSpeed = Math.Clamp( toTarget.Length * 1.15f, 220f, 440f );
		var lungeVel = lungeDir * lungeSpeed + Vector3.Up * (brain.Npc.IsFlyingActor ? 40f : 260f);

		string clip = brain.Npc.Puppet.HasSubmode( brain.Npc.Puppet.ArmedMode, "fire3" ) ? "fire3" : "fire";
		bool waitMarker12 = brain.Npc.Puppet.HasDelayedMarker( clip, 12 );
		brain.QueueJump( lungeVel, waitMarker12 );
		brain.Npc.DarkJedi?.BeginSwing( clip, dmg, durSec );

		brain.SharedAttackCooldownUntil = Time.Now + durSec;
		state.NextUpdate = Time.Now + durSec + cooldownSec;
		return false;
	}
}

/// <summary>
/// TurretFire (p0=fireMs, p1=turnDegPerSec, p2=maxYawDeg, p3=maxPitchDeg, p4=rangeJku,
/// p5=berserkHpRatio, p6=berserkFireMs, p7=berserkSelfDestructMs, p8=leadChance) — OpenJKDF2 sithAICmd.c:1679.
/// Slews turret yaw/pitch joints (8 &amp; 7) toward target, and goes berserk firing wildly before self-destructing below p5 HP!
/// </summary>
internal sealed class TurretFireInstinct : ISithInstinct
{
	public string Name => "TurretFire";
	public SithAiMode UpdateModes => SithAiMode.Attacking;
	public SithAiMode UpdateBlockModes => SithAiMode.None;
	public SithAiEvent TriggerEvents => SithAiEvent.None;

	public bool Execute( SithAiBrain brain, AiInstinctEntry entry, SithInstinctState state, SithAiEvent evt, in SithAiEventData data )
	{
		if ( evt != SithAiEvent.None )
			return false;

		if ( !brain.IsLiveHostile( brain.CombatTarget ) || brain.Npc.Weaponry.PrimaryWeapon is null )
		{
			brain.IsTurretBerserk = false;
			brain.CombatTarget = null;
			brain.SetModes( SithAiMode.Searching, SithAiMode.Active | SithAiMode.Attacking | SithAiMode.TargetVisible );
			return true;
		}

		brain.Npc.Puppet.SetArmedMode( 1 );

		float fireIntervalSec = MathF.Max( 0.15f, entry.GetArg( 0, 1200f ) / 1000f );
		float turnRateDeg = Math.Clamp( entry.GetArg( 1, 90f ), 20f, 360f );
		float maxYaw = Math.Clamp( entry.GetArg( 2, 180f ), 15f, 180f );
		float maxPitch = Math.Clamp( entry.GetArg( 3, 180f ), 15f, 180f );
		float rangeJku = MathF.Max( 1.0f, entry.GetArg( 4, 6.0f ) );
		float berserkRatio = Math.Clamp( entry.GetArg( 5, 0.2f ), 0f, 0.9f );
		float berserkFireSec = MathF.Max( 0.15f, entry.GetArg( 6, 750f ) / 1000f );
		float berserkLifeSec = MathF.Max( 1.0f, entry.GetArg( 7, 10000f ) / 1000f );
		float leadChance = Math.Clamp( entry.GetArg( 8, 0f ), 0f, 1f );

		float maxHp = MathF.Max( 1f, brain.Npc.MaxHealth );
		bool isBerserk = berserkRatio > 0f && brain.Npc.Health < maxHp * berserkRatio;

		if ( isBerserk )
		{
			brain.IsTurretBerserk = true;
			if ( state.Param1 <= 0f )
			{
				state.Param0 = Time.Now - 0.1f;
				state.Param1 = Time.Now + berserkLifeSec;
			}
			else if ( Time.Now >= state.Param1 )
			{
				// Berserk timer expired -> violent self-destruct!
				var selfKill = new DamageInfo( maxHp * 4f, brain.Npc.GameObject, brain.Npc.GameObject )
				{
					Position = brain.Npc.EyePosition
				};
				selfKill.Tags.Add( "blast" );
				((Component.IDamageable)brain.Npc).OnDamage( selfKill );
				return true;
			}

			brain.TurretYaw = Game.Random.Float( -maxYaw, maxYaw );
			brain.TurretPitch = Game.Random.Float( -MathF.Min( maxPitch, 70f ), MathF.Min( maxPitch, 70f ) );
			brain.Npc.Puppet.SetTurretAim( brain.TurretYaw, brain.TurretPitch );

			if ( Time.Now >= state.Param0 )
			{
				var aimDir = brain.Npc.WorldRotation * Rotation.From( -brain.TurretPitch, brain.TurretYaw, 0f ).Forward;
				brain.Npc.Weaponry.FireInDirection( aimDir, error: 0.08f );
				state.Param0 = Time.Now + berserkFireSec;
			}

			state.NextUpdate = Time.Now + 0.05f;
			return false;
		}

		brain.IsTurretBerserk = false;
		if ( brain.EvaluateTargetSight( rangeJku ) != SithSightStatus.Visible )
		{
			brain.SetModes( SithAiMode.Searching, SithAiMode.Active | SithAiMode.Attacking | SithAiMode.TargetVisible );
			return true;
		}

		// Compute local desired yaw & pitch relative to turret base orientation.
		var muzzle = brain.Npc.Weaponry.ComputeMuzzlePosition();
		var aimPos = SithAiBrain.GetTargetAimPoint( brain.CombatTarget );
		var toTarget = aimPos - muzzle;
		float dist = toTarget.Length;
		var worldDir = dist > 1e-3f ? toTarget / dist : brain.Npc.WorldRotation.Forward;

		if ( leadChance > 0f && Game.Random.Float( 0f, 1f ) < leadChance )
		{
			var vel = SithAiBrain.GetTargetVelocity( brain.CombatTarget );
			float projSpeed = MathF.Max( 400f, brain.Npc.Weaponry.PrimaryWeapon.SpeedJku * brain.UnitScale );
			if ( vel.LengthSquared > 16f )
				worldDir = (worldDir * projSpeed + vel).Normal;
		}

		var localDir = brain.Npc.WorldRotation.Inverse * worldDir;
		float desiredYaw = Math.Clamp( MathF.Atan2( localDir.y, localDir.x ) * (180f / MathF.PI), -maxYaw, maxYaw );
		float horiz = MathF.Sqrt( localDir.x * localDir.x + localDir.y * localDir.y );
		float desiredPitch = Math.Clamp( MathF.Atan2( localDir.z, MathF.Max( 1e-3f, horiz ) ) * (180f / MathF.PI), -maxPitch, maxPitch );

		float dt = Math.Clamp( Time.Delta, 0.01f, 0.1f );
		float step = turnRateDeg * dt;
		brain.TurretYaw = SlewAngle( brain.TurretYaw, desiredYaw, step, wrap360: maxYaw >= 179f );
		brain.TurretPitch = SlewAngle( brain.TurretPitch, desiredPitch, step, wrap360: false );
		brain.Npc.Puppet.SetTurretAim( brain.TurretYaw, brain.TurretPitch );

		if ( Time.Now >= state.Param0 )
		{
			var fireDir = brain.Npc.WorldRotation * Rotation.From( -brain.TurretPitch, brain.TurretYaw, 0f ).Forward;
			brain.Npc.Weaponry.FireInDirection( fireDir, error: 0.03f );
			state.Param0 = Time.Now + fireIntervalSec;
		}

		state.NextUpdate = Time.Now + 0.02f;
		return false;
	}

	private static float SlewAngle( float current, float target, float maxStep, bool wrap360 )
	{
		float diff = target - current;
		if ( wrap360 )
		{
			diff %= 360f;
			if ( diff > 180f ) diff -= 360f;
			if ( diff < -180f ) diff += 360f;
		}

		if ( MathF.Abs( diff ) <= maxStep )
			return target;

		float next = current + MathF.Sign( diff ) * maxStep;
		if ( wrap360 )
		{
			next %= 360f;
			if ( next > 180f ) next -= 360f;
			if ( next < -180f ) next += 360f;
		}
		return next;
	}
}
