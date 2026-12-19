using System;
using System.Collections.Generic;

namespace SithEngine;

/// <summary>
/// Clean-room implementation of retail JKDF2 00_AIFramePatrol.cog / JklThing.Frames waypoint patrolling.
/// Drives a SithNpc along its .JKL frame waypoints while awake &amp; Searching without interfering with combat or sleep.
/// </summary>
[Title( "Sith NPC Patrol" )]
[Category( "Sith Engine" )]
[Library( "sith_npc_patrol" )]
public sealed class SithNpcPatrol : Component
{
	[Property] public List<Vector3> Waypoints { get; set; } = [];
	[Property] public List<Rotation> WaypointRotations { get; set; } = [];
	[Property] public float PatrolSpeed { get; set; } = 1.0f;
	[Property] public float FramePause { get; set; } = 1.0f;
	[Property] public int RouteStyle { get; set; } = 0; // 0 = Circular, 1 = Linear ping-pong, 2 = Random
	[Property] public float MaxPause { get; set; } = 10.0f;

	private SithNpc _npc;
	private int _currentIndex;
	private int _direction = 1;
	private float _pauseUntil;
	private bool _movingToWaypoint;

	protected override void OnStart()
	{
		_npc = Components.Get<SithNpc>();
		_currentIndex = Waypoints.Count > 1 ? 1 : 0;
		_pauseUntil = Time.Now + 0.5f;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || Waypoints is null || Waypoints.Count < 2 )
			return;

		_npc ??= Components.Get<SithNpc>();
		if ( !_npc.IsValid() || _npc.Health < 1f || _npc.Brain is null )
			return;

		var modes = _npc.Brain.Modes;
		// Only patrol while awake and Searching (never hijack Sleeping, Active, Attacking, or Fleeing!).
		if ( modes.HasFlag( SithAiMode.Sleeping ) ||
			modes.HasFlag( SithAiMode.Active ) ||
			modes.HasFlag( SithAiMode.Attacking ) ||
			modes.HasFlag( SithAiMode.Fleeing ) ||
			!modes.HasFlag( SithAiMode.Searching ) )
		{
			_movingToWaypoint = false;
			return;
		}

		if ( Time.Now < _pauseUntil )
			return;

		_currentIndex = Math.Clamp( _currentIndex, 0, Waypoints.Count - 1 );
		var goal = Waypoints[_currentIndex];
		float dist = (goal - _npc.WorldPosition).WithZ( 0f ).Length;

		if ( dist <= 42f )
		{
			_movingToWaypoint = false;
			if ( _currentIndex < WaypointRotations.Count )
				_npc.Brain.LookInDirection( WaypointRotations[_currentIndex].Forward );

			float pause = FramePause > 0.01f
				? FramePause
				: Game.Random.Float( 2.0f, MathF.Max( 2.5f, MaxPause ) );
			_pauseUntil = Time.Now + pause;
			AdvanceWaypoint();
			return;
		}

		if ( !_movingToWaypoint || !modes.HasFlag( SithAiMode.Moving ) )
		{
			_movingToWaypoint = true;
			float speed = Math.Clamp( PatrolSpeed, 0.5f, 2.0f );
			_npc.Brain.RequestMoveTo( goal, speed, stopDistance: 36f, respectLockout: false );
		}
	}

	private void AdvanceWaypoint()
	{
		if ( Waypoints.Count < 2 )
			return;

		if ( RouteStyle == 2 )
		{
			int next = Game.Random.Int( 0, Waypoints.Count - 1 );
			if ( next == _currentIndex )
				next = (_currentIndex + 1) % Waypoints.Count;
			_currentIndex = next;
			return;
		}

		_currentIndex += _direction;
		if ( _currentIndex >= Waypoints.Count )
		{
			if ( RouteStyle == 1 )
			{
				_direction = -1;
				_currentIndex = Waypoints.Count - 2;
			}
			else
			{
				_currentIndex = 0;
			}
		}
		else if ( _currentIndex < 0 )
		{
			_direction = 1;
			_currentIndex = 1;
		}
	}
}
