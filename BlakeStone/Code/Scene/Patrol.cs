using Sandbox;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	PatrolPath path;

	BlakeDoor DoorAt( int x, int y )
	{
		if ( World.Areas.Tile( x, y ) is < 88 or > 105 ) return null;
		foreach ( var d in World.Doors )
			if ( d.IsValid() && d.X == x && d.Y == y ) return d;
		return null;
	}

	bool TileBlocked( int x, int y, bool diagonal )
	{
		if ( (uint)x >= 64 || (uint)y >= 64 ) return true;
		if ( DoorAt( x, y ) is { } d ) return diagonal && !d.Open;
		return World.Areas.Tile( x, y ) is >= 1 and <= 105 || World.Blockers.Contains( y * 64 + x );
	}

	bool Occupied( Vector3 pos, float width, float height )
	{
		bool Overlap( Vector3 other, float radius, float tall )
		{
			var delta = pos - other;
			return MathF.Abs( delta.x ) < width + radius && MathF.Abs( delta.y ) < width + radius &&
				delta.z < tall && delta.z > -height;
		}
		foreach ( var a in World.Actors )
			if ( a != this && a.IsValid() && a.Solid && a.Health > 0 &&
				Overlap( a.Position, a.Def.Width / 2, Height * a.Def.HeightScale ) ) return true;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( p.GetComponentInParent<IDamageable>() is { Health: > 0 } &&
				Overlap( p.WorldPosition - World.WorldPosition, p.BodyRadius, p.BodyHeight ) ) return true;
		return false;
	}

	enum MoveResult { Blocked, Waiting, Moved }

	MoveResult GridMove( Vector3 dest, bool patrol = false )
	{
		if ( dest == Position ) return MoveResult.Blocked;
		int x = BlakeWorld.Cell( dest.x ), y = BlakeWorld.Cell( dest.y );
		if ( DoorAt( x, y ) is { } center )
		{
			if ( !center.ActorOpen() ) return MoveResult.Blocked;
			if ( !center.Open ) return MoveResult.Waiting;
		}
		else if ( TileBlocked( x, y, false ) ) return MoveResult.Blocked;
		float radius = Def.Width / 2, margin = Math.Min( radius, 40 );
		for ( int i = BlakeWorld.Cell( dest.x - margin ); i <= BlakeWorld.Cell( dest.x + margin ); i++ )
			for ( int j = BlakeWorld.Cell( dest.y - margin ); j <= BlakeWorld.Cell( dest.y + margin ); j++ )
			{
				if ( DoorAt( i, j ) is { } door )
				{
					if ( !door.Open ) return door.ActorOpen() ? MoveResult.Waiting : MoveResult.Blocked;
				}
				else if ( TileBlocked( i, j, false ) ) return MoveResult.Blocked;
			}
		if ( Occupied( dest, radius, Height * Def.HeightScale ) ) return MoveResult.Blocked;
		var point = World.WorldPosition + dest;
		var ground = Scene.Trace.Ray( point + Vector3.Up * 18, point - Vector3.Up * 4096 ).WithTag( "world" ).Run();
		if ( !ground.Hit || ground.StartedSolid || point.z - ground.EndPosition.z > 72 || (patrol && (ground.EndPosition.z - point.z is < -10 or > 18)) ) return MoveResult.Blocked;
		if ( patrol )
		{
			Yaw = (dest - Position).EulerAngles.yaw;
			dest = dest.WithZ( ground.EndPosition.z - World.WorldPosition.z );
		}
		LocalPosition = Position = dest;
		return MoveResult.Moved;
	}

	void PatrolMove( float dt )
	{
		path ??= new( Yaw );
		int x = BlakeWorld.Cell( Position.x ), y = BlakeWorld.Cell( Position.y );
		path.Select( x, y, Position.x, Position.y, Level.GetCell( World.Areas.Map.Entities, x, y ) ?? 0 );
		int gx = BlakeWorld.Cell( path.X ), gy = BlakeWorld.Cell( path.Y );
		bool diagonal = gx != x && gy != y;
		if ( !diagonal && DoorAt( gx, gy ) is { Open: false } door && door.ActorOpen() ) return;
		if ( !TileBlocked( gx, gy, diagonal ) && (!diagonal || !TileBlocked( gx, y, true ) && !TileBlocked( x, gy, true )) )
		{
			var (px, py) = path.Advance( Position.x, Position.y, Def.Speed * dt );
			var result = GridMove( new( px, py, Position.z ), true );
			if ( result == MoveResult.Waiting ) return;
			if ( result == MoveResult.Moved ) { path.Moved(); return; }
			path.SweepBlocked( Position.x, Position.y );
		}
		Yaw = path.Blocked( x, y, static () => Game.Random.Int( 0, 1 ) == 1 );
	}
}
