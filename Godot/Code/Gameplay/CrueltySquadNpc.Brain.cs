using System;

namespace CrueltySquad;

/// <summary>
/// How they behave, a tick of the game's 30 a second at a time.
/// <list type="bullet">
/// <item>Enemies (E_Grunt_Movement_New.gd) look about, and half of them pace between where they stood and a spot 5 m off.
/// One spots a player who's been in view in front of it for half a second in all. After that it alternates between
/// closing in and standing to shoot (its shoot mode, tossed for every 55 ticks), in bursts of a second and a half. Out of
/// sight it goes where it last looked up the way to you, which it only does every pathing_frequency ticks, and it gives
/// up after 2000 ticks. It never runs away.</item>
/// <item>Civilians (Stupid_Civilian.gd) stroll in straight lines, bounce off walls, and stop for anyone within 4 m.
/// Scared, they run the same way and never stop.</item>
/// <item>Fleshrats and zombies (flesh_rat.gd) come straight at a player within 20 m, bouncing off what's in the way; the
/// rats leap.</item>
/// </list>
/// </summary>
public sealed partial class CrueltySquadNpc
{
	float _distance = float.MaxValue, _lineOfSight, _lineOfSightUp, _idleYaw, _groundZ;
	bool _still, _corpseStill, _faces, _inWater;
	int _corpseCheck;
	TimeUntil _stuckCheck = 1, _attackOver = 0;
	Vector3 _stuckFrom;

	bool Rat => WalkRate > 0;

	void StartBrain()
	{
		// Only E_Grunt_Movement_New.gd varies the speed, by a metre a second either way.
		_speed = MoveSpeed;
		if ( !Civilian && !Rat && MoveSpeed != 0 )
			_speed += Random.Shared.Float( -1, 1 );

		_groundZ = WorldPosition.z;
		_lookYaw = Turns ? Random.Shared.Float( 0, 360 ) : WorldRotation.Yaw();
		if ( Civilian || Rat )
			Stroll( _speed );
		_idleYaw = _lookYaw;
		WorldRotation = Rotation.FromYaw( _lookYaw );

		if ( !Civilian && !Rat && !Crusher && !NoPatrol && _speed != 0 && KnockSound is null && Random.Shared.Int( 0, 1 ) == 0 )
		{
			_patrolA = WorldPosition;
			_patrolB = WorldPosition + Rotation.FromYaw( Random.Shared.Float( 0, 360 ) ).Forward * 5 * Inch;
		}
	}

	void RunBrain( int ticks, float dt )
	{
		FindTarget();
		CheckWater();

		for ( var i = 0; i < ticks; i++ )
		{
			_time++;
			_still = false;
			if ( Civilian )
				ThinkCivilian();
			else if ( Rat )
				ThinkRat();
			else
				ThinkEnemy();
			if ( IsDead || !GameObject.IsValid() )
				return;
		}

		// Standing about, but a portal can still open under its feet.
		if ( _still && !AtPortal( dt ) )
			return;
		if ( Civilian || Rat )
			Bounce( dt );
		else
			Move( dt );
	}

	float DistanceToTarget => _target.IsValid() ? _target.WorldPosition.Distance( WorldPosition ) / Inch : float.MaxValue;

	bool Grounded => !Controller.IsValid() || Controller.IsOnGround;

	// ---- E_Grunt_Movement_New.gd ----

	void ThinkEnemy()
	{
		if ( !_target.IsValid() )
		{
			WaitForPlayer();
			return;
		}

		if ( _distance == float.MaxValue || _time % 20 == 0 )
			_distance = DistanceToTarget;
		if ( CivKiller )
			_spotted = true;
		if ( _distance > AiDistance )
		{
			_still = Grounded;
			return;
		}

		if ( _time % 55 == 0 )
			_shootMode = Random.Shared.Int( 0, 1 ) == 1 || (CivKiller && _shootMode);
		if ( _speed == 0 )
		{
			_shootMode = true;
			if ( _spotted )
				FaceTarget();
		}

		if ( !_spotted )
			WaitForPlayer();
		TrackPlayer();

		// Far off and out of view, it only bothers with the rest now and then.
		if ( !_sightPotential && _distance > 20 && _time % 20 != 0 && !_alerted && !_spotted )
			return;

		if ( _time % 5 == 0 && _sightPotential )
		{
			var to = _target.WorldPosition - WorldPosition;
			_lineOfSight = Rotation.FromYaw( _lookYaw ).Forward.Dot( to.WithZ( 0 ).Normal );
			_lineOfSightUp = to.Normal.z;
		}
		if ( _time % 20 == 0 && _distance < 30 )
			CheckAhead();

		if ( _spotted )
			PlayerSpotted();
		if ( _spotted && _path.Count > 0 && ((_distance > EngageDistance && (!_shootMode || Melee)) || !_inSight) )
			FollowPath();
		else if ( _inSight )
			Engage();
		else
			_reaction = Math.Clamp( _reaction, 0, ReactionTime + 1 ) - 5 * Tick;
	}

	/// <summary>wait_for_player(): standing about, looking round, and for some pacing; or on its way to a noise, at a walk.</summary>
	void WaitForPlayer()
	{
		if ( _path.Count > 0 && _speed != 0 )
		{
			FollowPath();
			return;
		}

		Play( "Idle" );
		if ( _time % _alertness == 0 )
		{
			_alerted = false;
			if ( _patrolA is { } a && _patrolB is { } b && Random.Shared.Int( 0, 4 ) == 1 )
			{
				PathTo( _patrolFlag ? b : a );
				_patrolFlag = !_patrolFlag;
			}
			_idleYaw = Random.Shared.Float( 0, 360 );
		}

		if ( Turns )
		{
			_lookYaw = LerpYaw( _lookYaw, _idleYaw, 0.6f * Tick );
			WorldRotation = Rotation.FromYaw( _lookYaw );
		}
		if ( Grounded )
			_velocity = _velocity.WithX( 0 ).WithY( 0 );
	}

	/// <summary>
	/// track_player(): a ray at the player, 100 m long, that only the level stops. Seeing them in front of it for half a
	/// second in all is enough; from then on it knows them at a glance, until something comes between.
	/// </summary>
	void TrackPlayer()
	{
		var aim = AimPoint;
		if ( Eye.Distance( aim ) <= 100 * Inch )
		{
			var tr = Scene.Trace.Ray( Eye, aim ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "debris", "trigger", "ragdoll", "water" ).Run();
			var sees = !tr.Hit || (tr.GameObject.IsValid() && tr.GameObject.Root == _target.Root);
			if ( sees )
			{
				_sightPotential = true;
				var above = _target.WorldPosition.z - WorldPosition.z > 21 * Inch;
				if ( _lineOfSight > 0 && !above && _lineOfSightUp < 0.8f )
				{
					_spotTime -= Tick;
					if ( _spotTime < 0 )
						_inSight = _spotted = true;
				}
			}
			else
			{
				_inSight = false;
				_sightPotential = false;
			}
		}

		if ( _inSight )
		{
			_outOfSight = 0;
		}
		else if ( _spotted && ++_outOfSight > 2000 )
		{
			_spotted = false;
			_outOfSight = 0;
			_velocity = Vector3.Zero;
		}
	}

	/// <summary>player_spotted(): the way to the player every pathing_frequency ticks, and wandering 3 m about when it's run out.</summary>
	void PlayerSpotted()
	{
		if ( _speed == 0 )
			return;
		if ( _time % PathingFrequency == 0 )
			PathTo( _target.WorldPosition );
		else if ( _path.Count == 0 )
			PathTo( WorldPosition + new Vector3( Random.Shared.Float( -3, 3 ), Random.Shared.Float( -3, 3 ), 0 ) * Inch );
	}

	/// <summary>
	/// active(): stand, face the player and, once it has reacted (0.6 s, for most), shoot or strike: for as long as its
	/// burst lasts, then holding off for as long again.
	/// </summary>
	void Engage()
	{
		if ( Grounded )
			_velocity = _velocity.WithX( 0 ).WithY( 0 );
		FaceTarget();
		if ( _attackOver )
			Play( "Idle" );

		if ( _burst >= BurstSize )
			_burstReloading = true;
		if ( _burst <= 0 )
			_burstReloading = false;
		if ( _burstReloading )
			_burst -= Tick * 10;

		_reaction = Math.Clamp( _reaction, 0, ReactionTime + 1 ) + 15 * Tick;
		if ( _reaction <= ReactionTime || (_burstReloading && !CivKiller) )
			return;
		_burst += Tick * 10;
		Attack();
	}

	/// <summary>AI_shoot() on whatever it fights with.</summary>
	void Attack()
	{
		if ( Melee )
		{
			if ( _nextMelee )
				Strike();
		}
		else if ( Armed || AcidSpray )
		{
			Shoot();
			if ( AcidSpray )
				_attackOver = 0.2f;
		}
	}

	/// <summary>find_path(): straight to the next point, at a third of its speed unless it's after someone.</summary>
	void FollowPath()
	{
		if ( _path.Count == 0 || _speed == 0 )
		{
			Play( "Idle" );
			return;
		}
		if ( CivKiller )
			Attack();

		if ( _attackOver )
		{
			var moving = _velocity.WithZ( 0 ).Length > 0.3f * Inch;
			Play( moving ? "Run" : "Idle", rate: moving && _spotted ? 2 : 1 );
			PlayMovement();
			_footstep += Tick;
			if ( moving && _footstep > 0.35f && FootstepSound is not null )
			{
				_footstep = 0;
				var step = Sound.Play( FootstepSound, WorldPosition );
				if ( step.IsValid() )
					step.Pitch = 1 + Random.Shared.Float( -0.2f, 0.2f );
			}
		}

		var to = _path[0] - WorldPosition;
		var flat = to.WithZ( 0 );
		if ( Grounded )
		{
			var want = flat.Normal * _speed * (_spotted ? 1 : 0.33f) * Inch;
			_velocity = Vector3.Lerp( _velocity.WithZ( 0 ), want, 5 * Tick ).WithZ( _velocity.z );
		}
		if ( flat.Length > 1 )
		{
			_lookYaw = LerpYaw( _lookYaw, Rotation.LookAt( flat ).Yaw(), 5 * Tick );
			WorldRotation = Rotation.FromYaw( _lookYaw );
		}

		// Squarely in front of a portal, before it turns into it; and then there's nothing to reach but the other side.
		var near = _beyond is null || _path.Count > 2 ? 1 + PathingSize : _path.Count == 2 ? 0.4f : 0;
		if ( flat.Length < near * Inch && MathF.Abs( to.z ) < 2 * Inch )
		{
			_path.RemoveAt( 0 );
			return;
		}

		// Getting nowhere (there's no navmesh yet, or something's in the way that it doesn't know of): think again.
		if ( _stuckCheck )
		{
			_stuckCheck = 1;
			var moved = WorldPosition.Distance( _stuckFrom );
			_stuckFrom = WorldPosition;
			if ( moved < _speed * (_spotted ? 0.15f : 0.05f) * Inch )
				_path.Clear();
		}
	}

	bool PathTo( Vector3 goal )
	{
		// Half way through one: what it was doing goes on at the other side.
		if ( _portal is not null )
			return true;
		_beyond = null;

		var nav = Scene.NavMesh;
		if ( nav is null || !nav.IsEnabled || nav.IsGenerating )
		{
			_path = [goal];
			return true;
		}
		if ( PathThroughPortal( nav, goal ) )
			return true;

		// As the game's navigation server has it, the nearest place it can get to.
		var target = nav.GetClosestPoint( goal ) ?? goal;
		var path = nav.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = WorldPosition, Target = target } );
		if ( !path.IsValid || path.Points.Count == 0 )
			return false;

		_path = path.Points.Select( p => p.Position ).ToList();
		if ( _path.Count > 1 )
			_path.RemoveAt( 0 );
		return true;
	}

	/// <summary>
	/// The velocity ray (Body/Velocity_Ray, 1.4 m ahead, every 20 ticks). A door that breaks gets broken down if it's been
	/// alerted; one just pacing turns back at it. Doors that can't be broken (lift doors) it opens, and glass and the
	/// like it goes through once it's after someone.
	/// </summary>
	void CheckAhead()
	{
		var from = WorldPosition + Vector3.Up * 0.69f * Inch;
		var ahead = Rotation.FromYaw( _lookYaw ).Forward;
		var tr = Scene.Trace.Ray( from, from + ahead * 1.446f * Inch ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "debris", "trigger", "player", "ragdoll", "water" ).Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() )
			return;

		var door = tr.GameObject.Components.GetInAncestorsOrSelf<Sandbox.Mapping.Door>();
		var breakable = tr.GameObject.Components.GetInAncestorsOrSelf<CrueltySquadBreakable>();
		if ( breakable.IsValid() )
		{
			if ( _spotted || (_alerted && door.IsValid()) )
			{
				breakable.Break( tr.HitPosition, ahead );
			}
			else if ( door.IsValid() && _patrolA is { } home && !_patrolFlag )
			{
				PathTo( home );
				_patrolFlag = true;
			}
			return;
		}

		if ( door.IsValid() && _velocity.WithZ( 0 ).Length > 0.2f * Inch
			&& door.State is Sandbox.Mapping.Door.DoorState.Closed or Sandbox.Mapping.Door.DoorState.Closing )
			door.Open( GameObject );
	}

	/// <summary>crusher: move()'s 100 damage to whatever it ran into.</summary>
	void Crush()
	{
		if ( _velocity.WithZ( 0 ).Length <= 2 * Inch )
			return;
		var radius = Controller.IsValid() ? Controller.Radius : 16;
		var from = WorldPosition + Vector3.Up * EyeHeight * 0.4f * Inch;
		var tr = Scene.Trace.Sphere( radius, from, from + _velocity.WithZ( 0 ).Normal * 8 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "debris", "trigger", "water" ).Run();
		if ( !tr.Hit || !tr.GameObject.IsValid() || !_crushNext )
			return;
		_crushNext = Tick;
		tr.GameObject.Components.GetInAncestorsOrSelf<Component.IDamageable>()
			?.OnDamage( new DamageInfo { Damage = 100, Position = tr.HitPosition, Origin = from, Attacker = GameObject } );
	}

	TimeUntil _crushNext;

	// ---- Stupid_Civilian.gd ----

	void ThinkCivilian()
	{
		if ( _distance == float.MaxValue || _time % 22 == 0 )
		{
			_distance = DistanceToTarget;
			_faces = _distance is < 4 or > 100;
		}

		if ( _target.IsValid() )
		{
			if ( _distance > 40 )
			{
				Play( "Idle" );
				_still = Grounded;
				return;
			}
			if ( _faces && !_fleeing && !Free )
			{
				FaceTarget();
				_velocity = _velocity.WithX( 0 ).WithY( 0 );
				Play( "Idle" );
				return;
			}
		}

		if ( _time % 200 == 0 && !_fleeing )
		{
			switch ( Random.Shared.Int( 0, 2 ) )
			{
				case 1:
					_velocity = _velocity.WithX( 0 ).WithY( 0 );
					break;
				case 2:
					Stroll( _speed );
					break;
			}
		}

		if ( _velocity.WithZ( 0 ).Length > 0.5f * Inch )
			Play( _fleeing ? "Run" : "Walk", rate: _fleeing ? 2 : 1 );
		else
			Play( "Idle" );
	}

	/// <summary>Off in any direction at this speed (m/s), facing the way it goes.</summary>
	void Stroll( float speed )
	{
		_velocity = (Rotation.FromYaw( Random.Shared.Float( 0, 360 ) ).Forward * speed * Inch).WithZ( _velocity.z );
		FaceVelocity();
	}

	void FaceVelocity()
	{
		var flat = _velocity.WithZ( 0 );
		if ( flat.Length < 0.4f * Inch )
			return;
		_lookYaw = Rotation.LookAt( flat ).Yaw();
		WorldRotation = Rotation.FromYaw( _lookYaw );
	}

	/// <summary>set_flee(): a civilian runs, any way at all, and doesn't stop. The other scripts do nothing with it.</summary>
	void Bolt()
	{
		if ( _fleeing || !Civilian )
			return;
		_fleeing = true;
		if ( !_inWater )
			_speed = RunSpeed;
		Stroll( _speed );
	}

	/// <summary>set_water(), going in or coming out: civilians stop for good and float up, rats sink slowly.</summary>
	void CheckWater()
	{
		if ( !Civilian && !Rat )
			return;
		var inWater = CrueltySquadUnderwater.InAnyWater( Scene, WorldPosition + Vector3.Up * EyeHeight * 0.5f * Inch );
		if ( inWater == _inWater )
			return;
		_inWater = inWater;
		if ( Rat )
		{
			_velocity = _velocity.WithZ( 0 );
			return;
		}
		_speed = 0;
		_velocity = new Vector3( 0, 0, _velocity.z * 0.1f );
	}

	/// <summary>The scripts' GRAVITY, m/s².</summary>
	float Gravity => !_inWater ? 22 : Rat ? 2 : IsDead ? 1 : -4;

	// ---- flesh_rat.gd ----

	void ThinkRat()
	{
		if ( !_target.IsValid() )
		{
			_velocity = _velocity.WithX( 0 ).WithY( 0 );
			Play( "Idle" );
			return;
		}

		var distance = DistanceToTarget;
		if ( Jumper && distance is < 3 and > 1 && Grounded )
			_velocity = (_velocity * 2).WithZ( MathF.Max( _velocity.z * 2, 0 ) + 5 * Inch );

		if ( distance < EngageDistance || distance > 20 )
		{
			FaceTarget();
			_velocity = _velocity.WithX( 0 ).WithY( 0 );
			if ( distance < EngageDistance )
			{
				if ( _nextMelee )
					Strike();
				Play( "Attack" );
			}
			return;
		}

		if ( _time % 20 == 0 )
		{
			_velocity = (_target.WorldPosition - WorldPosition).Normal * _speed * Inch;
			FaceVelocity();
		}
		Play( _velocity.WithZ( 0 ).Length > 0.4f * Inch ? "Walk" : "Idle", rate: WalkRate );
	}

	// ---- Moving ----

	/// <summary>
	/// move_and_collide() and bounce(), as civilians and rats go: in a straight line until something's in the way, then off
	/// it at the angle they came. A civilian landing from more than 7 m takes 50 damage.
	/// </summary>
	void Bounce( float dt )
	{
		if ( AtPortal( dt ) )
		{
			MoveThroughPortal( dt );
			return;
		}

		var radius = Math.Clamp( (Controller.IsValid() ? Controller.Radius : 10) * 0.8f, 1, 16 );
		var from = WorldPosition + Vector3.Up * (radius + 6);
		var flat = _velocity.WithZ( 0 );
		if ( flat.Length > 1 )
		{
			var hit = Scene.Trace.Sphere( radius, from, from + flat * dt + flat.Normal * 4 ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "npc", "player", "debris", "trigger", "ragdoll", "water" ).Run();
			if ( hit.Hit && !hit.StartedSolid && hit.Normal.z <= 0.9f && hit.Normal.Dot( _velocity ) < 0 )
			{
				_velocity = Vector3.Reflect( _velocity, hit.Normal );
				FaceVelocity();
			}
		}

		var falling = _velocity.z;
		flat = _velocity.WithZ( 0 );
		Move( dt );

		// Held up by something the ray missed (a corner, a ledge at head height): back the way it came.
		if ( flat.Length > 0.5f * Inch && _velocity.WithZ( 0 ).Length < flat.Length * 0.5f )
		{
			_velocity = (-flat).WithZ( _velocity.z );
			FaceVelocity();
		}

		if ( !Grounded )
			return;
		if ( Civilian && !FallProof && falling < -5 * Inch && MathF.Abs( WorldPosition.z - _groundZ ) > 7 * Inch )
			OnDamage( new DamageInfo { Damage = 50, Position = WorldPosition, Origin = WorldPosition } );
		_groundZ = WorldPosition.z;
	}

	void Move( float dt )
	{
		if ( !Controller.IsValid() || !Controller.Enabled )
			return;
		if ( AtPortal( dt ) )
		{
			MoveThroughPortal( dt );
			return;
		}

		if ( Controller.IsOnGround && _velocity.z < 0 )
			_velocity = _velocity.WithZ( 0 );
		_velocity.z -= Gravity * Inch * dt;

		// Thrown or floating up: the controller holds on to the ground unless it's told to let go.
		if ( Controller.IsOnGround && _velocity.z > 1 )
			Controller.Punch( Vector3.Zero );
		Controller.Velocity = _velocity;
		Controller.Move();
		if ( Crusher )
			Crush();
		_velocity = Controller.Velocity;
	}

	/// <summary>
	/// A body keeps going the way it was, slowing by a twentieth a tick (a rat's by a tenth), and falls: shot off a ledge,
	/// it goes over. Further hits shove it on.
	/// </summary>
	void MoveCorpse( float dt )
	{
		if ( _gibbed )
			return;
		if ( AtPortal( dt ) )
		{
			_corpseStill = false;
			MoveThroughPortal( dt );
			return;
		}
		var slowed = MathF.Pow( Rat ? 0.9f : 0.95f, dt / Tick );
		_velocity = new Vector3( _velocity.x * slowed, _velocity.y * slowed, _velocity.z - Gravity * Inch * dt );
		if ( _corpseStill && _velocity.WithZ( 0 ).Length < 0.1f * Inch && ++_corpseCheck % 15 != 0 )
		{
			_velocity = Vector3.Zero;
			return;
		}

		const float Radius = 5;
		var lift = Vector3.Up * (Radius + 0.2f);
		var at = WorldPosition + lift;
		var left = _velocity * dt;
		_corpseStill = false;
		for ( var i = 0; i < 3 && left.Length > 0.01f; i++ )
		{
			var tr = Scene.Trace.Sphere( Radius, at, at + left ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "npc", "player", "debris", "trigger", "ragdoll", "water" ).Run();
			if ( tr.StartedSolid )
			{
				_velocity = Vector3.Zero;
				_corpseStill = true;
				return;
			}
			at = tr.EndPosition;
			if ( !tr.Hit )
				break;
			at += tr.Normal * 0.1f;
			left *= 1 - tr.Fraction;
			left -= tr.Normal * MathF.Min( left.Dot( tr.Normal ), 0 );
			_velocity -= tr.Normal * MathF.Min( _velocity.Dot( tr.Normal ), 0 );
			if ( tr.Normal.z > 0.7f )
				_corpseStill = true;
		}
		WorldPosition = at - lift;
	}

	/// <summary>How long the animation it's just been given lasts, in seconds at normal speed.</summary>
	float AnimationLength()
	{
		try
		{
			return Renderer.IsValid() && Renderer.Sequence is { } sequence ? MathF.Max( sequence.Duration, 0.1f ) : 0.5f;
		}
		catch ( NullReferenceException )
		{
			return 0.5f;
		}
	}
}
