using System;

namespace Descent;

// descent_ai.lua, OnThinkActive and Descent_UpdateFlightAI.
public sealed partial class DescentRobot
{
	enum Move { Rest, Approach, Retreat, ChargeRetreat, Orbit, Evade, Recover, Path }
	float _roll, _floorAt, _floor, _obstacleAt, _mineAt, _contactAt;
	int _frame;
	bool _runFrom;
	Vector3 _normal;
	Angles _spin;
	static float AngleDifference( float a, float b ) => (a - b + 540) % 360 - 180;
	static Angles ToAngles( Vector3 direction ) => Rotation.LookAt( direction ).Angles();

	void ApplyAngularTurn( Angles angular, float dt )
	{
		float bank = _roll + Math.Clamp( -angular.yaw * (0x4ec4 / 131072f) - _roll, -45 * dt, 45 * dt );
		var rot = WorldRotation * Rotation.FromRoll( -_roll ) * Rotation.FromAxis( Vector3.Right, -angular.pitch * dt )
			* Rotation.FromYaw( angular.yaw * dt ) * Rotation.FromRoll( bank );
		if ( SetCollisionAngles( rot ) ) _roll = bank;
	}

	void FaceDirection( Vector3 direction, float turn, float dt )
	{
		if ( direction.LengthSquared < 0.001f ) return;
		turn = MathF.Max( turn, 0.001f );
		if ( RobotIndex == 14 )
		{
			var a = ToAngles( direction );
			var b = ToAngles( Forward );
			float decay = Damping( Math.Clamp( Profile.drag * 2.5f, 0, 1 ), dt );
			float Spin( float goal, float current, float old )
			{
				float delta = AngleDifference( goal, current ) / turn;
				if ( MathF.Abs( delta ) < 22.5f ) delta *= 4;
				if ( delta * old < 0 && MathF.Abs( delta ) < 45 ) delta /= 4;
				return delta * decay;
			}
			_spin = new( Spin( a.pitch, b.pitch, _spin.pitch ), Spin( a.yaw, b.yaw, _spin.yaw ), 0 );
			ApplyAngularTurn( _spin, dt );
			return;
		}
		var goal = direction.Normal;
		var facing = Forward.Dot( goal ) < 1 - dt / 2 ? Forward + goal * (dt / turn) : goal;
		facing = facing.Length < 1f / 256 ? goal : facing.Normal;
		var up = Right.Cross( facing );
		SetCollisionAngles( Rotation.LookAt( facing, up.LengthSquared < 0.0001f ? Up : up.Normal ) );
	}

	Vector3 Orbit( Vector3 v, float dt )
	{
		int shift = 0;
		if ( dt < 1f / 32 ) shift = 3;
		else while ( dt < 0.25f ) { dt *= 2; shift++; }
		int phase = ((_frame + (shift + 1) * EntIndex * 13) >> (4 + shift)) & 3;
		return phase switch
		{
			0 => new( v.z, v.y, -v.x ),
			1 => new( -v.z, v.y, v.x ),
			2 => new( -v.y, v.x, v.z ),
			_ => new( v.y, -v.x, v.z )
		};
	}

	bool Incoming()
	{
		var profile = Profile;
		if ( profile.evadeSpeed <= 0 ) return false;
		var shared = Shared;
		if ( shared.Shots.Count == 0 && shared.Projectiles.Count == 0 ) return false;
		var origin = WorldPosition;
		var forward = Forward;
		bool Threat( GameObject projectile, Vector3 velocity, DescentShot shot = null )
		{
			var offset = projectile.WorldPosition - origin;
			if ( offset.LengthSquared is <= 0.001f or > 640000 || velocity.LengthSquared <= 0.001f ) return false;
			var toward = offset.Normal;
			return forward.Dot( toward ) > profile.fieldOfView && velocity.Normal.Dot( -toward ) > 0.875f
				&& (shot is null || shot.InCurrentMine) && CanSee( projectile );
		}
		foreach ( var shot in shared.Shots )
			if ( shot.IsValid() && shot.OwnerRobot != this && !shot.Mine && Threat( shot.GameObject, shot.Speed, shot ) ) return true;
		foreach ( var projectile in shared.Projectiles )
			if ( projectile.Object.IsValid() && projectile.Shooter != GameObject && Threat( projectile.Object, projectile.Velocity ) ) return true;
		return false;
	}

	(Vector3, Move) Steer( GameObject target, Vector3? point, Vector3 v, float distance, float dt )
	{
		if ( target.IsValid() && !_runFrom && Incoming() ) return (Orbit( v, dt ), Move.Evade);
		if ( _mine.IsValid() && MineSteer( target, point, distance, dt ) is { } mineMove ) return mineMove;
		if ( Navigate( target ) is { } path ) return (path, Move.Approach);
		if ( !target.IsValid() || _aiState == 1 || _aiGoal is 1 or 4 ) return (Vector3.Zero, Move.Rest);
		if ( RobotIndex == 7 || _runFrom ) return (-v, Move.Retreat);
		if ( Info.AttackType == 1 )
		{
			if ( distance < 300 && _contactAt - Time.Now > Profile.firingWait / 4 )
				return Game.Random.Int( 1, 4 ) == 1 ? (Orbit( v, dt ), Move.Orbit) : (-v, Move.ChargeRetreat);
			return (v, Move.Approach);
		}
		float circle = MathF.Max( Profile.circleDistance * MovementScale, 1 ) + Body( target ).GetBounds().Size.Length / 2 + (EntIndex & 15) * 5;
		if ( distance < circle ) return (-v, Move.Retreat);
		return distance < circle * 2 ? (Orbit( v, dt ), Move.Orbit) : (v, Move.Approach);
	}

	float FloorAvoidance()
	{
		if ( Time.Now < _floorAt ) return _floor;
		_floorAt = Time.Now + 0.1f;
		_floor = 0;
		float radius = VisualRadius, descent = MathF.Max( -Velocity.z, 0 ) * 0.2f;
		float look = radius * 1.25f + descent;
		var tr = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * look )
			.WithoutTags( FloorExclusions ).Run();
		if ( !tr.Hit || tr.StartedSolid || tr.Normal.z < 0.5f ) return 0;
		var ceiling = MovementHull( WorldPosition, WorldPosition + Vector3.Up * radius * 0.25f );
		if ( ceiling.StartedSolid ) return 0;
		return _floor = Math.Clamp( look * (1 - tr.Fraction) / MathF.Max( radius / 2, 1 ), 0, 1 ) * ceiling.Fraction;
	}

	float _nextDoorUse;
	Vector3 AvoidWorld( Vector3 direction )
	{
		if ( Time.Now >= _obstacleAt )
		{
			_obstacleAt = Time.Now + 0.1f;
			var hit = MovementHull( WorldPosition, WorldPosition + direction * 192 );
			bool blocked = hit.Hit && (!Enemy.IsValid() || hit.GameObject != Body( Enemy ));
			_normal = blocked ? hit.Normal : Vector3.Zero;
			// A mine door opens on contact, not on an anticipatory hull probe.
			if ( blocked && _mine.IsValid() && hit.GameObject.IsValid() &&
				hit.GameObject.GetComponent<DescentWall>() is { } wall && wall.Level == _mine &&
				_mine.CanRobotOpen( wall.Segment, wall.Side, RobotIndex, _behavior ) ) _normal = Vector3.Zero;
			// descent_ai.lua permits only robot 7 to use an obstructing door.
			if ( blocked && RobotIndex == 7 && Time.Now >= _nextDoorUse && hit.GameObject.IsValid()
				&& hit.GameObject.GetComponentInParent<Sandbox.Mapping.Door>() is IPressable door )
			{
				_nextDoorUse = Time.Now + 1;
				var request = new IPressable.Event( this, new Ray( WorldPosition, direction ) );
				if ( door.CanPress( request ) ) door.Press( request );
			}
		}
		// descent_ai.lua slideDirection preserves the input magnitude on a clear scan.
		if ( _normal == Vector3.Zero ) return direction;
		var slide = direction - _normal * MathF.Min( direction.Dot( _normal ), 0 );
		if ( slide.LengthSquared < 0.001f ) slide = _normal;
		return slide.LengthSquared > 0.001f ? slide.Normal : direction;
	}

	void Flight( float dt )
	{
		_frame++;
		var profile = Profile;
		UpdatePerception( dt );
		if ( UpdateImpact( dt, profile ) ) return;
		var target = ValidTarget( Enemy ) ? Enemy : null;
		Vector3? point = null;
		if ( target.IsValid() )
		{
			if ( Visibility_ > 0 )
			{
				_lastSeenEnemy = target;
				point = _lastSeenPosition = TargetPosition( target );
			}
			else if ( DescentCloak.IsCloaked( target ) ) point = TargetPosition( target );
			else if ( target == _hitTarget && _hitPosition.HasValue && Time.Now < _hitTargetUntil ) point = _hitPosition;
			else if ( target == _alertTarget && _alertPosition.HasValue && Time.Now < _alertUntil ) point = _alertPosition;
			else if ( target == _lastSeenEnemy ) point = _lastSeenPosition;
			if ( !point.HasValue ) target = null;
		}
		else if ( !_runFrom )
		{
			target = Remember( _huntTarget, out point ) ? _huntTarget : Remember( _heardTarget, out point ) ? _heardTarget : null;
		}
		var offset = (point ?? Center) - Center;
		var to = offset.Normal;
		var (dir, mode) = Steer( target, point, to, QuickMagnitude( offset ), dt );
		if ( _muzzleRecoveryDirection is { } recovery && Time.Now < _muzzleRecoveryUntil ) (dir, mode) = (recovery, Move.Recover);
		if ( mode == Move.Path )
		{
			FollowMineVelocity( dir, dt );
			_multiAgitation = target.IsValid() ? 70 : 0;
			TryMineDrop( target, mode );
			return;
		}
		float floor = FloorAvoidance();
		dir = Crowd( dir, target, mode );
		if ( mode != Move.Rest ) dir = AvoidWorld( dir );
		var v = Velocity;
		float step = MovementScale * dt;
		switch ( mode )
		{
			case Move.Rest: break;
			case Move.Orbit: v += dir * (32 * step); break;
			case Move.Retreat: v += dir * (16 * step); break;
			case Move.ChargeRetreat:
				int choice = (EntIndex ^ ((_frame + 3 * EntIndex) >> 5)) & 3;
				var side = choice switch { 0 => Up, 1 => -Up, 2 => Right, _ => -Right };
				v += (dir * 16 + side * 32) * step;
				break;
			case Move.Evade:
				float ratio = Math.Clamp( Health / MathF.Max( StartHealth, 1 ), 0, 1 );
				v += dir * (32 * step * (Forward.Dot( to ) > profile.fieldOfView && Visibility_ > 0 ? profile.evadeSpeed + ratio : 1));
				break;
			default:
				float alignment = Forward.Dot( v.Normal );
				if ( floor > 0 && Forward.WithZ( 0 ).LengthSquared > 0.001f && v.WithZ( 0 ).LengthSquared > 0.001f )
					alignment = Forward.WithZ( 0 ).Normal.Dot( v.WithZ( 0 ).Normal );
				if ( alignment < 0.75f ) v = v * 0.5f + dir * (32 * step);
				else v += dir * (16 * (Difficulty + 5) * step);
				break;
		}
		v.z += floor * 64 * step;
		float max = MathF.Max( profile.maxSpeed * MovementScale * (profile.attackType == 1 && mode == Move.Approach ? 2 : 1), 0 );
		if ( floor > 0 )
		{
			if ( v.x * v.x + v.y * v.y > max * max ) { v.x *= 0.75f; v.y *= 0.75f; }
			if ( MathF.Abs( v.z ) > max ) v.z *= 0.75f;
		}
		else if ( v.Length > max ) v *= 0.75f;
		Velocity = v * Damping( Math.Clamp( profile.drag, 0, 1 ), dt );
		if ( target.IsValid() ) FaceDirection( _waypoint.HasValue && _pursuing ? dir : to, profile.turnTime, dt );
		else if ( mode != Move.Rest && Velocity.LengthSquared > 1 ) FaceDirection( Velocity, profile.turnTime, dt );
		_multiAgitation = !target.IsValid() ? 0 : mode == Move.Evade ? 81 : mode == Move.Rest ? 71 : 70;
		TryMineDrop( target, mode );
	}

	void TryMineDrop( GameObject target, Move mode )
	{
		if ( Time.Now >= _mineAt && ((RobotIndex == 10 && GopherAlwaysMines && Velocity.LengthSquared > 1)
			|| (_runFrom && target.IsValid() && Visibility_ > 0 && mode != Move.Rest)) ) DropMine();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsBoss ) UpdateAmbient();
		if ( !IsProxy && _deathStart is { } start && GameMount.Current is not null ) { UpdateDeath( Time.Now - start ); return; }
		if ( _parts is null ) return;
		if ( IsProxy )
		{
			UpdateRemoteMorph();
			if ( Cloaked || _wasCloaked ) TintParts();
			_wasCloaked = Cloaked;
			return;
		}
		if ( Dead || GameMount.Current?.Pig is null ) return;
		if ( Senses?.Disturbance is { } noise && noise.Kind == Sandbox.Npcs.StimulusKinds.Gunshot )
			Shared.Gunfire( noise.Source, noise.Position, noise.Expiry );
		if ( Difficulty != Math.Clamp( GlobalDifficulty, 0, 4 ) ) ApplyDifficulty( GlobalDifficulty, false );
		RefreshCandidates();
		if ( Morph() ) return;
		float dt = Math.Clamp( Time.Delta, 0.001f, 0.2f );
		RecoverSourceFlinch( false );
		Animate( _frame == 0 ? 0 : dt );
		RecoverSourceFlinch( true );
		Flight( _frame == 0 ? 0.001f : dt );
		TrySourceShot();
		TryContact();
		UpdateSpecial();
		// Swept hull with the wall-normal component removed on contact (PHYSICS.C).
		float remaining = dt;
		for ( int i = 0; i < 8 && remaining > 0 && Velocity.LengthSquared > 0; i++ )
		{
			var hit = MovementHull( WorldPosition, WorldPosition + Velocity * remaining );
			if ( hit.StartedSolid ) break;
			WorldPosition = hit.EndPosition;
			if ( _mine.IsValid() ) UpdateMineSegment();
			if ( !hit.Hit ) break;
			MineContact( hit.GameObject );
			OnContact( hit.GameObject );
			Velocity -= hit.Normal * MathF.Min( 0, Velocity.Dot( hit.Normal ) );
			remaining *= 1 - hit.Fraction;
		}
	}
}
