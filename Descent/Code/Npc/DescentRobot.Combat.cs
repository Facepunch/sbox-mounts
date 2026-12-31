using System;

namespace Descent;

// Port of descent_combat.lua (fire deadline + the source shot scheduler) and the firing half of shared.lua
// (gun positions, muzzle checks, projectile velocity, Descent_CanFireAt). VJ's range-attack scheduler is
// replaced by TrySourceShot, which is what the addon already drove directly.
public sealed partial class DescentRobot
{
	float _nextFire;
	int _rapidfireCount;
	int _nextGunIndex;
	Vector3? _muzzleRecoveryDirection;
	float _muzzleRecoveryUntil;

	/// <summary>RangeAttackMaxDistance = 200 * DescentMovementScale (Init).</summary>
	const float RangeAttackMaxDistance = 200 * MovementScale;

	/// <summary>ENT.HasRangeAttack: set by each robot's shared.lua.</summary>
	[Property] public bool HasRangeAttack { get; set; } = true;

	/// <summary>Descent_AdvanceFireDeadline.</summary>
	internal float AdvanceFireDeadline()
	{
		int slot = Difficulty;
		float wait = Info.FiringWait[slot];
		int count = _rapidfireCount + 1;
		float interval = wait;
		if ( count < Info.RapidFireCount[slot] )
		{
			_rapidfireCount = count;
			interval = MathF.Min( 1f / 8, wait / 2 );
		}
		else _rapidfireCount = 0;
		_nextFire = Time.Now + interval;
		return interval;
	}

	/// <summary>Descent_GetNextGunPosition: returns the muzzle position and the 1-based gun number used.</summary>
	internal (Vector3 Position, int Gun) NextGunPosition()
	{
		var stats = Info;
		int count = stats.GunCount;
		if ( count > 0 )
		{
			int gun = (_nextGunIndex % count) + 1;
			if ( AnimatedGunPosition( gun ) is { } animated ) return (animated, gun);
		}
		return (Center + Forward * 24, 1);
	}

	/// <summary>Descent_CheckMuzzle.</summary>
	bool CheckMuzzle( Vector3 position )
	{
		var trace = Scene.Trace.Ray( WorldPosition, position ).IgnoreGameObjectHierarchy( GameObject ).WithoutTriggers().Run();
		if ( trace.Hit || trace.StartedSolid )
		{
			var normal = trace.Normal;
			if ( normal.LengthSquared < 0.001f ) normal = WorldPosition - position;
			if ( normal.LengthSquared > 0.001f )
			{
				_muzzleRecoveryDirection = normal.Normal;
				_muzzleRecoveryUntil = Time.Now + 0.5f;
			}
			return false;
		}
		return true;
	}

	/// <summary>Descent_CanFireAt: returns (canFire, reason).</summary>
	(bool, string) CanFireAt( GameObject enemy, Vector3? muzzleOverride = null )
	{
		if ( _animationReaction == "flinch" ) return (false, "flinch");
		if ( _runFrom ) return (false, "run_from");
		if ( _morphEnd is { } morph && Time.Now < morph ) return (false, "morph");
		if ( !enemy.IsValid() ) return (false, "no_target");
		if ( !LivingActor( enemy ) ) return (false, "target_dead");
		var muzzle = muzzleOverride ?? NextGunPosition().Position;
		if ( !CheckMuzzle( muzzle ) ) return (false, "muzzle_blocked");
		if ( !ValidTarget( enemy ) ) return (false, "target_ineligible");
		var targetPosition = TargetPosition( enemy );
		var offset = targetPosition - Center;
		if ( offset.Length >= RangeAttackMaxDistance ) return (false, "out_of_range");
		var (visible, trace) = Visibility( enemy, muzzle );
		if ( visible == 2 )
			return (Forward.Dot( QuickDirection( targetPosition - muzzle ) ) >= 7f / 8, "aim_alignment");
		// No line of sight: only homing weapons may fire blind, and only if the shot has room to fly.
		if ( !(WeaponProfile?.Homing ?? false) ) return (false, "no_line_of_sight");
		return (WorldPosition.Distance( trace.HitPosition ) > 40 * MovementScale, "homing_clearance");
	}

	/// <summary>Descent_TrySourceShot: the per-think fire scheduler.</summary>
	void TrySourceShot()
	{
		if ( Dead || _runFrom || !HasRangeAttack || Info.AttackType == 1 ) return;
		if ( _impactSkipAi > 0 ) return;
		if ( _animationReaction == "flinch" ) return;
		if ( _aiState != 5 || _aiGoal == 4 || Time.Now < _nextFire ) return;
		var enemy = Enemy;
		var (muzzle, gun) = NextGunPosition();
		var (canFire, _) = CanFireAt( enemy, muzzle );
		if ( !canFire ) return;

		if ( DescentCloak.ShouldSkipRobotShot( this, enemy ) )
		{
			AdvanceFireDeadline();
			_nextGunIndex = gun;
			_aiGoal = 6;
			_animationReaction = "recoil";
			return;
		}

		_nextGunIndex = gun;
		if ( !FireProjectile( enemy, muzzle ) ) return;
		_multiAgitation = 94;
		RecordAwarenessEvent( 1, WorldPosition, enemy );
		AdvanceFireDeadline();
		_aiGoal = 6;
		_animationReaction = "recoil";
	}

	/// <summary>RangeAttackProjVel.</summary>
	Vector3 ProjectileVelocity( Vector3 projectilePosition )
	{
		var weapon = WeaponProfile;
		int difficulty = Math.Clamp( Difficulty, 0, 4 );
		float speed = weapon?.Speed[difficulty] ?? 150;
		var enemy = Enemy;
		var direction = Forward;
		if ( enemy.IsValid() )
		{
			// Aim spread shrinks with difficulty: (4 - difficulty) Descent units.
			float spread = (4 - difficulty) * UnitScale;
			var aim = TargetPosition( enemy ) + new Vector3( Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ), Game.Random.Float( -spread, spread ) );
			direction = (aim - projectilePosition).Normal;
		}
		return direction * speed * MovementScale;
	}
}
