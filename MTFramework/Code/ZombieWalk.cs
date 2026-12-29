using System;
using DeadRising.Formats.Models;
using Sandbox;

namespace DeadRising.Mount;

/// <summary>
/// A zombie's aimless wandering while the game runs: it stands a while, turns, then shambles forward at its walk's
/// own pace, following the floor. A wall, an object or a drop ahead stops it; past its leash it heads back home.
/// When it sees the player in front of it, or hears them close by, it turns and shambles after them (see <see cref="Chase"/>).
/// </summary>
public sealed class ZombieWalk : Component
{
	/// <summary>Ground covered at normal playback, in inches a second (the walk clip's root travel over its length).</summary>
	[Property] public float Speed { get; set; } = 20;
	[Property] public int Seed { get; set; }
	[Property] public Vector3 Home { get; set; }
	[Property] public float Leash { get; set; } = 400;

	const float Knee = 20, Eyes = 60, Probe = 24, Step = 18, Drop = 40, TurnSpeed = 90, ChaseTurnSpeed = 120, CheckEvery = 0.2f;

	Wander _plan;
	SkinnedModelRenderer _renderer;
	float _stand, _walk, _turnLeft, _sinceCheck, _distance, _bearing;
	bool _walking, _chasing;

	/// <summary>Whether it is following someone now.</summary>
	public bool Chasing => _chasing;

	protected override void OnStart()
	{
		_renderer = GetComponent<SkinnedModelRenderer>();
		_plan = new Wander( Seed );
		NextLeg();
	}

	protected override void OnUpdate()
	{
		if ( _renderer is null ) return;
		float dt = Time.Delta;
		_sinceCheck += dt;
		bool check = _sinceCheck >= CheckEvery;
		if ( check )
		{
			_sinceCheck = 0;
			Sense();
		}
		if ( _chasing ) { Pursue( dt, check ); return; }

		if ( !_walking )
		{
			_stand -= dt;
			if ( _stand <= 0 ) SetWalking( true );
			return;
		}

		if ( MathF.Abs( _turnLeft ) > 0.1f )
		{
			var turn = MathF.Sign( _turnLeft ) * MathF.Min( MathF.Abs( _turnLeft ), TurnSpeed * dt );
			Turn( turn );
			_turnLeft -= turn;
		}

		_walk -= dt;
		if ( _walk <= 0 ) { NextLeg(); return; }
		if ( !Advance( dt, check ) ) NextLeg( back: true );
	}

	/// <summary>Looks for the player (the camera that follows them) and starts or stops following.</summary>
	void Sense()
	{
		if ( Scene.Camera is not { } eye )
		{
			if ( _chasing ) Lose();
			return;
		}
		var me = new System.Numerics.Vector2( WorldPosition.x, WorldPosition.y );
		var them = new System.Numerics.Vector2( eye.WorldPosition.x, eye.WorldPosition.y );
		_distance = (them - me).Length();
		_bearing = Chase.Bearing( me, WorldRotation.Yaw(), them );
		bool follows = Chase.Follows( _chasing, _distance, _bearing );
		// Seen from further than it can hear, only with nothing solid between its eyes and theirs.
		if ( follows && !_chasing && _distance >= Chase.Hear && !InSight( eye.WorldPosition ) ) follows = false;
		if ( follows && !_chasing ) _chasing = true;
		else if ( !follows && _chasing ) Lose();
	}

	void Lose()
	{
		_chasing = false;
		NextLeg();
	}

	/// <summary>Turns toward the player, then shambles at them; stands once within reach or while turning far round.</summary>
	void Pursue( float dt, bool check )
	{
		var turn = MathF.Sign( _bearing ) * MathF.Min( MathF.Abs( _bearing ), ChaseTurnSpeed * dt );
		Turn( turn );
		_bearing -= turn;
		bool walk = _distance > Chase.Reach && MathF.Abs( _bearing ) < 60;
		if ( walk != _walking ) SetWalking( walk );
		if ( walk ) Advance( dt, check );   // held by a wall or a drop, it keeps facing them and waits
	}

	void Turn( float degrees ) => WorldRotation = Rotation.FromYaw( WorldRotation.Yaw() + degrees );

	/// <summary>One step forward along the floor; false (without moving) when a wall, object or drop is in the way.</summary>
	bool Advance( float dt, bool check )
	{
		var forward = WorldRotation.Forward.WithZ( 0 ).Normal;
		var next = WorldPosition + forward * (Speed * _renderer.PlaybackRate * dt);
		if ( check )
		{
			if ( Blocked( forward ) ) return false;
			var floor = Scene.Trace.Ray( next + Vector3.Up * Step, next + Vector3.Down * Drop ).Run();
			if ( !floor.Hit ) return false;
			next = next.WithZ( floor.HitPosition.z );
		}
		WorldPosition = next;
		return true;
	}

	bool InSight( Vector3 eye ) => !Scene.Trace.Ray( WorldPosition + Vector3.Up * Eyes, eye ).Run().Hit;

	bool Blocked( Vector3 forward )
	{
		var from = WorldPosition + Vector3.Up * Knee;
		return Scene.Trace.Ray( from, from + forward * Probe ).Run().Hit;
	}

	/// <summary>Stand, then walk the next leg: away from what stopped it, or home once past the leash.</summary>
	void NextLeg( bool back = false )
	{
		var leg = _plan.Next();
		_stand = leg.Stand;
		_walk = leg.Walk;
		var home = Wander.HomeTurn( new( WorldPosition.x, WorldPosition.y ), WorldRotation.Yaw(), new( Home.x, Home.y ), Leash );
		_turnLeft = home ?? (back ? Wander.Signed( 180 + leg.Turn / 3 ) : leg.Turn);
		SetWalking( false );
	}

	void SetWalking( bool walking )
	{
		_walking = walking;
		_renderer.Animation.Parameters.Set( ZombieModelLoader.Walking, walking, true );   // kept if the graph is recreated
	}
}
