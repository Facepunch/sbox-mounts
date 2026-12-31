using System;
using Sandbox.Movement;

namespace FromSoftware;

/// <summary>
/// Helps people at the upper end of a ladder. The engine only climbs straight up, where rails or a roof can be in the way, and whoever
/// walks off the edge to climb down would fall past it.
/// </summary>
[Hide]
public sealed class MapLadder : Component
{
	/// <summary>How far below the top people get on and off, how fast, and how long that takes at most.</summary>
	const float GetsOff = 8, GetsOn = 16, Speed = 220, LongestStep = 0.6f;

	/// <summary>How far from the ladder someone who climbs down is caught, how far above and below the top, and the pitch from which the engine climbs the other way.</summary>
	const float Reach = 34, Above = 12, Below = 60, LooksDown = 50;

	/// <summary>A hatch can be too narrow to fall into, so there whoever is this close to its middle is caught.</summary>
	const float HatchReach = 12;

	/// <summary>Others have a curb in front of them. Whoever is this close to the top and pushes against it is helped over.</summary>
	const float CurbReach = 20;

	/// <summary>Who gets stuck this close below the top for this long, under a narrow hatch, is helped too.</summary>
	const float StuckBelow = 48, StuckTime = 0.25f, StuckSpeed = 40;

	/// <summary>How far past the top to look for a floor, in which steps, and how far below it.</summary>
	const float FloorReach = 45, FloorStep = 15, FloorBelow = 36;

	/// <summary>Where the floor is further below the top than this, only a step further is clear of the ladder.</summary>
	const float LowFloor = 10;

	/// <summary>How far below the top there is room to get on at the latest, and in which steps to look for it.</summary>
	const float LowestHold = 80, HoldStep = 8;

	/// <summary>How fast climbers are drawn to the middle.</summary>
	const float DrawSpeed = 40;

	/// <summary>Where the game puts someone who has climbed it, and where someone is while climbing, at the same height.</summary>
	[Property] public Vector3 Top { get; set; }
	[Property] public Vector3 Edge { get; set; }

	PlayerController climber;
	Vector3 goal;
	bool descends;
	TimeSince timeSinceStart, timeSinceMoving, timeSinceFree;

	protected override void OnFixedUpdate()
	{
		if ( !climber.IsValid() && !FindClimber() ) return;

		var way = goal - climber.WorldPosition;
		var arrives = way.Length <= Speed * Time.Delta;
		climber.WorldPosition = arrives ? goal : climber.WorldPosition + way.Normal * Speed * Time.Delta;
		climber.Body.Velocity = 0;

		// The engine only holds on to what it touches, which it notices a moment later
		var ladder = climber.GetComponent<MoveModeLadder>();
		if ( descends && ladder.IsValid() ) ladder.ClimbingObject = GameObject;
		if ( arrives && (!descends || climber.Mode == ladder) || timeSinceStart > LongestStep ) climber = null;
	}

	bool FindClimber()
	{
		foreach ( var player in Scene.GetAll<PlayerController>() )
		{
			if ( player.IsProxy ) continue;
			descends = ClimbsDown( player );
			if ( !descends && !IsAtTop( player ) )
			{
				if ( player.Mode is MoveModeLadder ladder && ladder.ClimbingObject == GameObject ) Center( player );
				continue;
			}

			if ( (descends ? FindHold( player ) : FindFloor( player )) is not { } place ) continue;
			(climber, goal, timeSinceStart) = (player, place, 0);
			return true;
		}

		return false;
	}

	/// <summary>
	/// Where to put someone who has climbed it: at some ladders the floor starts a step after the game's place. Null if there is
	/// nothing to stand on, as where a ladder leads to the next map.
	/// </summary>
	Vector3? FindFloor( PlayerController player )
	{
		var isEmpty = true;
		var ahead = (Top - Edge).WithZ( 0 ).Normal;
		for ( var step = 0f; step <= FloorReach; step += FloorStep )
		{
			// Whoever only touches the edge with the rim of their body slides off again
			var width = player.BodyRadius;
			var place = Top + ahead * step + Vector3.Up;
			var floor = Scene.Trace.Box( new Vector3( width, width, 1 ), place + Vector3.Up * LowFloor, place + Vector3.Down * FloorBelow ).WithoutTags( "player", "trigger" ).Run();
			isEmpty &= !floor.Hit;
			if ( floor.Hit && !floor.StartedSolid && (step > 0 || floor.EndPosition.z > Top.z - LowFloor) ) return place.WithZ( MathF.Max( floor.EndPosition.z, place.z ) );
		}

		return isEmpty ? null : Top + Vector3.Up;
	}

	/// <summary>Where to put someone who climbs down: a hatch can be too narrow right below its edge.</summary>
	Vector3 FindHold( PlayerController player )
	{
		for ( var below = GetsOn; below <= LowestHold; below += HoldStep )
		{
			var place = Edge.WithZ( Top.z - below );
			if ( !Scene.Trace.Box( player.BodyBox(), place, place + Vector3.Up ).WithoutTags( "player", "trigger" ).Run().Hit ) return place;
		}

		return Edge.WithZ( Top.z - GetsOn );
	}

	/// <summary>Keeps whoever climbs in the middle. Without that someone could climb between the ladder and its wall.</summary>
	void Center( PlayerController player )
	{
		var way = (Edge - player.WorldPosition).WithZ( 0 );
		player.WorldPosition += way.ClampLength( DrawSpeed * Time.Delta );
	}

	bool IsAtTop( PlayerController player )
	{
		if ( player.Mode is not MoveModeLadder ladder || ladder.ClimbingObject != GameObject || player.WishVelocity.z <= 0 ) return false;
		if ( player.Velocity.z > StuckSpeed || player.WorldPosition.z < Top.z - StuckBelow ) timeSinceMoving = 0;
		return player.WorldPosition.z > Top.z - GetsOff || timeSinceMoving > StuckTime;
	}

	/// <summary>Whether someone just stepped off the edge above, into a hatch or against a curb, and would go down once on the ladder.</summary>
	bool ClimbsDown( PlayerController player )
	{
		if ( player.Mode is not MoveModeWalk ) return false;
		var place = player.WorldPosition;
		if ( place.z > Top.z + Above || place.z < Top.z - Below ) return false;
		var ahead = player.WishVelocity.Dot( Rotation.FromYaw( player.EyeAngles.yaw ).Forward );
		if ( player.EyeAngles.pitch > LooksDown ? ahead <= 0 : ahead >= 0 ) return false;
		if ( PushesCurb( player ) ) return true;
		if ( !player.IsOnGround ) return player.Velocity.z <= 0 && (place - WorldPosition).WithZ( 0 ).Length < Reach;
		return (place - Edge).WithZ( 0 ).Length < HatchReach;
	}

	bool PushesCurb( PlayerController player )
	{
		var isHeld = (player.WorldPosition - Top).WithZ( 0 ).Length < CurbReach && player.WishVelocity.Dot( (Edge - Top).WithZ( 0 ).Normal ) > StuckSpeed && player.Velocity.Length < StuckSpeed;
		if ( !isHeld ) timeSinceFree = 0;
		return isHeld && timeSinceFree > StuckTime;
	}
}
