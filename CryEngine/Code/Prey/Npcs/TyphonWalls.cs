using System;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>How a Mimic springs to a wall, clings to it, and comes off it again. The host decides it all.</summary>
public sealed partial class Typhon
{
	/// <summary>It has hold of a wall.</summary>
	[Sync( SyncFlags.FromHost )] internal bool IsOnWall { get; private set; }

	/// <summary>How high up the wall the game's own jumps get, and how far those go that are for a wall close by.</summary>
	static readonly (string Name, float High)[] WallJumps = { ("low", 1), ("medium", 1.95f), ("high", 2.99f) };
	const float CloseBy = 3.2f * Space.Metre;

	/// <summary>Where it jumped from and is on its way to, and which way the wall there faces.</summary>
	Vector3 wallFrom, wallAt, wallFacing;
	Rotation wallTurn;
	Move wallMove;
	float wallHold;
	TimeSince sinceWall;
	TimeUntil nextWall, nextGrip;

	SceneTrace WallTrace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).IgnoreDynamic();

	/// <summary>Looks for a wall to spring to: one to the side of someone, from which they're in reach, or any at all.</summary>
	internal Move FindWall( GameObject target )
	{
		if ( !nextWall || Airborne )
			return null;
		nextWall = 0.35f;
		var to = target.IsValid() ? (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal : Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward;
		foreach ( float yaw in new float[] { 40, -40, 65, -65, 90, -90, 115, -115 }.OrderBy( _ => Game.Random.Float() ).Take( 5 ) )
		{
			var way = Rotation.FromYaw( yaw ) * to * 6.5f * Space.Metre + Vector3.Up * Game.Random.Float( 0.6f, 2.6f ) * Space.Metre;
			var wall = WallTrace( Middle, Middle + way ).Run();
			if ( !wall.Hit || wall.StartedSolid || (wall.HitPosition - Middle).WithZ( 0 ).Length < 1.3f * Space.Metre )
				continue;
			if ( target.IsValid() )
			{
				float far = wall.HitPosition.Distance( target.WorldPosition ) / Space.Metre;
				if ( far is < 1.5f or > 10 || WallTrace( wall.HitPosition + wall.Normal * 20, MiddleOf( target ) ).IgnoreGameObjectHierarchy( target ).Run().Hit )
					continue;
			}
			if ( Onto( wall ) is { } move )
				return move;
		}
		return null;
	}

	/// <summary>What a player looks at, if that's a wall it can get to: where they look, or some way up it when that's near its foot.</summary>
	Move WallAimedAt()
	{
		var to = Aim - Middle;
		float far = to.WithZ( 0 ).Length / Space.Metre;
		bool up = Aim.z > WorldPosition.z + 1.1f * Space.Metre;
		// Further off, they have to mean it
		if ( far > (up ? 8 : 4.5f) )
			return null;
		if ( !up )
			to.z = 1.8f * Space.Metre;
		var wall = WallTrace( Middle, Middle + to + to.WithZ( 0 ).Normal * 12 ).Run();
		return wall.Hit && !wall.StartedSolid && (wall.HitPosition - Aim).WithZ( 0 ).Length < 0.6f * Space.Metre ? Onto( wall ) : null;
	}

	/// <summary>The jump that takes it to a place on a wall, or null when it can't hang on there.</summary>
	Move Onto( SceneTraceResult wall )
	{
		if ( MathF.Abs( wall.Normal.z ) > 0.25f )
			return null;
		var facing = wall.Normal.WithZ( 0 ).Normal;
		var at = wall.HitPosition + facing * RigSource.OffWall;
		at.z = Math.Clamp( at.z - 0.4f * Space.Metre, WorldPosition.z + 0.45f * Space.Metre, WorldPosition.z + 3.4f * Space.Metre );
		if ( !Grips( at, facing ) )
			return null;
		// Room for it there, and on the way
		var body = Vector3.Up * 0.4f * Space.Metre;
		var trace = Scene.Trace.Sphere( 0.24f * Space.Metre, Middle, at + body ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).Run();
		if ( trace.Hit || trace.StartedSolid )
			return null;
		(wallAt, wallFacing) = (at, facing);
		return wallMove = JumpFor( "wall", at.z - WorldPosition.z, (at - WorldPosition).WithZ( 0 ).Length );
	}

	/// <summary>Whether there's wall in front of all of it.</summary>
	bool Grips( Vector3 at, Vector3 facing )
	{
		var aside = facing.Cross( Vector3.Up ) * 0.3f * Space.Metre;
		foreach ( var part in new[] { Vector3.Up * 0.1f * Space.Metre + aside, Vector3.Up * 0.1f * Space.Metre - aside, Vector3.Up * 0.65f * Space.Metre + aside, Vector3.Up * 0.65f * Space.Metre - aside } )
		{
			var grip = WallTrace( at + part, at + part - facing * (RigSource.OffWall + 0.15f * Space.Metre) ).Run();
			if ( !grip.Hit || grip.StartedSolid )
				return false;
		}
		return true;
	}

	/// <summary>The one of the game's jumps that's the most like it.</summary>
	Move JumpFor( string which, float rises, float far )
	{
		var (name, _) = WallJumps.MinBy( x => MathF.Abs( x.High * Space.Metre - RigSource.UnderHold - rises ) );
		return name == "medium" && far >= CloseBy && which == "wall" ? Kind.Find( "wall" ) : Kind.Find( $"{which}_{name}_{(far < CloseBy ? "short" : "long")}" );
	}

	void BeginWall( Move move )
	{
		// A new one is found next time
		wallMove = null;
		(wallFrom, wallTurn, sinceWall, InAir) = (WorldPosition, WorldRotation, 0, false);
		IsOnWall = move.Name == "cling";
		wallHold = Target.IsValid() ? Game.Random.Float( 0.25f, 0.8f ) : Game.Random.Float( 1.2f, 4 );
		if ( !move.Name.StartsWith( "off_" ) )
			rested["wall"] = Time.Now + 6 * Game.Random.Float( 0.8f, 1.4f );
		drift = Vector3.Zero;
		if ( GetComponent<CharacterController>() is { } feet )
			feet.Velocity = Vector3.Zero;
	}

	void ActWall( Move move, float delta )
	{
		bool off = move.Name.StartsWith( "off_" );
		if ( !IsOnWall )
		{
			// As far along and as high up as the animation is
			Vector3 goes = animator.MotionBetween( 0, animator.Age ).Position, all = animator.MotionBetween( 0, animator.Length ).Position;
			float along = Math.Clamp( goes.x / all.x, 0, 1 ), up = Math.Clamp( goes.z / all.z, 0, 1 );
			var way = wallAt - wallFrom;
			var next = wallFrom + way.WithZ( 0 ) * along + Vector3.Up * way.z * up;
			var body = Vector3.Up * 0.35f * Space.Metre;
			if ( next.Distance( WorldPosition ) > 0.5f && Scene.Trace.Sphere( 0.2f * Space.Metre, WorldPosition + body, next + body ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).Run() is { Hit: true, StartedSolid: false } )
			{
				// Something has got in the way
				LeaveWall( Vector3.Zero );
				return;
			}
			WorldPosition = next;
			WorldRotation = Rotation.Slerp( wallTurn, Rotation.LookAt( -wallFacing ), Math.Clamp( along * 1.4f, 0, 1 ) );
			if ( !animator.Finished )
				return;
			if ( off )
			{
				WorldPosition = wallAt;
				if ( !Playable )
					GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
				Do( null );
				return;
			}
			(IsOnWall, sinceWall, nextGrip) = (true, 0, 0);
		}

		WorldPosition = Vector3.Lerp( WorldPosition, wallAt, Math.Clamp( delta * 25, 0, 1 ) );
		WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( -wallFacing ), Math.Clamp( delta * 18, 0, 1 ) );
		if ( nextGrip )
		{
			nextGrip = 0.25f;
			if ( !Grips( wallAt, wallFacing ) )
			{
				LeaveWall( wallFacing * Space.Metre );
				return;
			}
		}
		if ( Playable ? Pilot is not null : sinceWall < wallHold )
			return;
		if ( Playable )
		{
			LeaveWall( wallFacing * Space.Metre );
			return;
		}

		// At them, or down again
		if ( Target.IsValid() && IsLiveTarget( Target ) && Kind.Find( "leap_wall" ) is { } leap && DistanceTo( Target ) < leap.Far && Sees( Target ) && Game.Random.Float() < 0.7f )
		{
			var target = Target;
			Pin( false );
			Do( leap, target );
			return;
		}
		JumpOff( Game.Random.Float( 3, 6.5f ) * Space.Metre );
	}

	/// <summary>Leaps off backward, over its head, and comes down on the floor in front of the wall.</summary>
	void JumpOff( float far )
	{
		var body = Vector3.Up * 0.4f * Space.Metre;
		foreach ( float reach in new[] { far, far * 0.6f, 1.3f * Space.Metre } )
		{
			var over = WorldPosition + wallFacing * reach;
			var floor = WallTrace( over + body, over - Vector3.Up * 4 * Space.Metre ).Run();
			if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < 0.8f || Scene.Trace.Sphere( 0.24f * Space.Metre, WorldPosition + body, over + body ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).Run().Hit )
				continue;
			var down = Scene.Trace.Sphere( 0.24f * Space.Metre, over + body, floor.HitPosition + body ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).Run();
			if ( down.Hit || !Playable && Movement?.ProjectPoint( floor.HitPosition ) is null )
				continue;
			var move = JumpFor( "off", WorldPosition.z - floor.HitPosition.z, reach );
			var target = Target;
			wallAt = floor.HitPosition;
			Do( move, target );
			return;
		}
		LeaveWall( wallFacing * 4 * Space.Metre + Vector3.Up * 3 * Space.Metre );
	}

	/// <summary>It hasn't got hold of a wall any more, and goes wherever this takes it.</summary>
	void LeaveWall( Vector3 with )
	{
		Do( null );
		Pin( false );
		Throw( with );
	}

	// ---- For a player

	/// <summary>Gets hold of the wall that it's next to, in the air.</summary>
	bool CatchWall()
	{
		SceneTraceResult best = default;
		float nearest = 0.6f * Space.Metre;
		for ( int i = 0; i < 12; i++ )
		{
			var way = Rotation.FromYaw( i * 30 ).Forward;
			var wall = WallTrace( Middle, Middle + way * (Kind.Radius * Space.Metre + nearest) ).Run();
			if ( !wall.Hit || wall.StartedSolid || MathF.Abs( wall.Normal.z ) > 0.25f || wall.Distance - Kind.Radius * Space.Metre >= nearest )
				continue;
			(best, nearest) = (wall, wall.Distance - Kind.Radius * Space.Metre);
		}
		if ( !best.Hit )
			return false;
		var facing = best.Normal.WithZ( 0 ).Normal;
		var at = (best.HitPosition + facing * RigSource.OffWall).WithZ( WorldPosition.z );
		if ( !Grips( at, facing ) )
			return false;
		(wallAt, wallFacing) = (at, facing);
		return Do( Kind.Find( "cling" ) );
	}

	/// <summary>On a wall for as long as they like: then off it where they look, at someone, or straight down.</summary>
	void HoldOn( Connection player, bool jump, bool low )
	{
		if ( low )
		{
			LeaveWall( wallFacing * 1.2f * Space.Metre );
			return;
		}
		var looks = Pilot.EyeAngles.ToRotation().Forward;
		if ( player.Down( "attack2" ) && sinceWall > 0.15f && Kind.Find( "leap_wall" ) is { } leap && AimedAt( looks, leap.Far ) is { } target )
		{
			Do( leap, target );
			return;
		}
		if ( !jump )
			return;
		if ( looks.WithZ( 0 ).Normal.Dot( wallFacing ) < 0.1f )
		{
			// Away from it all the same, when it's the wall that they look at
			JumpOff( 4 * Space.Metre );
			return;
		}
		var way = looks.WithZ( 0 ).Normal;
		WorldRotation = Rotation.LookAt( way );
		LeaveWall( way * 8 * Space.Metre + Vector3.Up * (4.5f + 5 * Math.Clamp( looks.z, 0, 0.7f )) * Space.Metre );
	}
}
