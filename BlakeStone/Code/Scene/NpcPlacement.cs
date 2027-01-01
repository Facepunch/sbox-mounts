using Sandbox;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	bool Inside( Vector3 position )
	{
		var v = position - World.WorldPosition;
		return v.x >= 0 && v.y >= 0 && v.x < Tile * 64 && v.y < Tile * 64 && v.z >= -4 && v.z < Height;
	}

	// Only catalogue spawns enter here. EntitySpawner has already aligned the
	// transform upright, losing the original surface normal. Recheck against
	// the actual upright hull before publishing an actor or starting its AI.
	bool PlaceNpc()
	{
		var box = GetComponent<BoxCollider>( true );
		var size = box.Scale * WorldScale;
		var half = size * .5f;
		var hull = new BBox( -half, half ).Transform( new Transform( Vector3.Up * half.z, WorldRotation ) );
		var seed = WorldPosition;
		// The classic ceiling is a rendered plane. The tops of solid walls
		// are not a second playable floor.
		if ( !World.Portable )
		{
			if ( !Inside( seed ) ) return false;
			seed.z = World.WorldPosition.z;
		}
		if ( TryPlace( seed, seed, hull ) ) return true;

		// Recover the surface normal from the open side of a wall hit.
		// InternalSpawnNPC offsets ordinary NPCs by 32 along this normal.
		for ( int i = 0; i < 4; i++ )
		{
			var from = seed + Rotation.FromYaw( i * 90 ).Forward * 32;
			var end = seed.WithZ( seed.z + 18 );
			var tr = Scene.Trace.Ray( from + Vector3.Up * 18, end + (seed - from).Normal ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "blakeactor", "player" ).Run();
			if ( tr.Hit && !tr.StartedSolid && tr.EndPosition.Distance( end ) < .1f &&
				TryPlace( seed, seed + tr.Normal * 32, hull ) ) return true;
		}

		// Two eight-way rings like Sandbox SpawnPlacement. Leave room for
		// the actor footprint plus gmWolf3d's reserved-hull margin.
		float stride = Math.Max( hull.Size.x, hull.Size.y ) + 8;
		for ( int ring = 1; ring <= 2; ring++ )
			for ( int i = 0; i < 8; i++ )
			{
				var delta = Rotation.FromYaw( i * 45 ).Forward * (ring * stride);
				if ( TryPlace( seed, seed + delta, hull ) ) return true;
			}
		return false;
	}

	bool TryPlace( Vector3 seed, Vector3 point, BBox hull )
	{
		// sv_encounters.Floor uses a two-unit foot sweep followed by a
		// separate full standing hull. An actor cannot serve as the floor.
		var foot = new BBox( hull.Mins, hull.Maxs.WithZ( 2 ) );
		var floor = Scene.Trace.Box( foot, point + Vector3.Up * 32, point - Vector3.Up * 96 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "blakeactor", "player" ).Run();
		if ( !floor.Hit || floor.StartedSolid || floor.Normal.z < .7f ||
			floor.GameObject.IsValid() && floor.GameObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() ) return false;
		var pos = floor.EndPosition + Vector3.Up;
		if ( !World.Portable )
		{
			// EndPosition includes the physics sweep separation (0.03125 on
			// E1M1). Full-height actors fit exactly from contact to ceiling.
			float z = floor.HitPosition.z - World.WorldPosition.z;
			if ( z < -1 || z + hull.Maxs.z > Height + .01f || !Inside( pos ) ) return false;
			pos = pos.WithZ( Math.Min( pos.z, World.WorldPosition.z + Height - hull.Maxs.z ) );
		}

		// Keep corrections on the same side of a wall or closed door.
		if ( point != seed )
		{
			var end = seed.WithZ( pos.z + 18 );
			var path = Scene.Trace.Ray( pos + Vector3.Up * 18, end ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "blakeactor", "player" ).Run();
			if ( path.StartedSolid || path.Hit && path.EndPosition.Distance( end ) > .1f ) return false;
		}
		// Keep the floor out of the overlap probe without moving or
		// shortening the actual collider. The foot sweep already tested it.
		var probe = new BBox( hull.Mins.WithZ( Math.Max( 0, floor.EndPosition.z - pos.z ) ), hull.Maxs );
		var clear = Scene.Trace.Box( probe, pos, pos ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( clear.Hit || clear.StartedSolid ) return false;

		// Newly admitted actors may not yet appear in the physics broadphase.
		// The scene list is already authoritative, including same-tick spawns.
		foreach ( var other in World.Actors )
		{
			if ( !other.IsValid() || other.GameObject.IsDestroyed || other.Health <= 0 ) continue;
			var box = other.GetComponent<BoxCollider>( true );
			var half = box.Scale * other.WorldScale * .5f;
			var old = new BBox( -half, half ).Transform( new Transform( other.WorldPosition + Vector3.Up * half.z, other.WorldRotation ) );
			var d = pos - old.Center;
			var extent = (hull.Size + old.Size) * .5f + Vector3.One * 8;
			if ( MathF.Abs( d.x ) < extent.x && MathF.Abs( d.y ) < extent.y &&
				MathF.Abs( d.z + hull.Center.z ) < extent.z ) return false;
		}
		WorldPosition = pos;
		return true;
	}
}
