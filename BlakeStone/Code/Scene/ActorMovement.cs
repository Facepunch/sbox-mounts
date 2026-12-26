using Sandbox;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	Vector3 previousDir, sticky;
	double expires;

	MoveResult TryDirection( Vector3 dir, float step, bool commit )
	{
		if ( dir == Vector3.Zero ) return MoveResult.Blocked;
		var result = World.Portable ? PhysicalStep( dir * step ) : GridMove( Position + dir * step );
		waiting = result == MoveResult.Waiting;
		if ( result != MoveResult.Moved ) return result;
		previousDir = dir;
		if ( commit )
		{
			sticky = dir;
			expires = Time.Now + .75;
		}
		return result;
	}

	bool MoveStep( Vector3 dir, float step, bool followingPath )
	{
		if ( !followingPath && sticky != Vector3.Zero && Time.Now < expires && sticky.Dot( dir ) >= (World.Portable ? .5f : 0) )
		{
			if ( TryDirection( sticky, step, false ) == MoveResult.Moved ) return true;
			sticky = Vector3.Zero;
		}
		var result = TryDirection( dir, step, false );
		if ( result == MoveResult.Moved ) { sticky = Vector3.Zero; return true; }
		if ( result == MoveResult.Waiting ) return false;
		if ( TryDirection( new( dir.x, 0, 0 ), step, true ) == MoveResult.Moved ||
			TryDirection( new( 0, dir.y, 0 ), step, true ) == MoveResult.Moved ||
			TryDirection( previousDir, step, true ) == MoveResult.Moved ) return true;
		int sign = Game.Random.Int( 0, 1 ) == 0 ? 1 : -1;
		for ( int angle = 45; angle <= 135; angle += 45 )
			for ( int side = 1; side >= -1; side -= 2 )
				if ( TryDirection( Rotation.FromYaw( angle * sign * side ) * dir, step, true ) == MoveResult.Moved ) return true;
		if ( TryDirection( -dir, step, false ) == MoveResult.Moved ) return true;
		previousDir = Vector3.Zero;
		if ( World.Portable ) return false;
		var raw = Position + dir * step;
		int x = BlakeWorld.Cell( raw.x ), y = BlakeWorld.Cell( raw.y );
		if ( World.IsWallAtTile( x, y ) || World.Blockers.Contains( y * 64 + x ) ||
			Occupied( raw, Def.Width / 2, Height * Def.HeightScale ) ) return false;
		LocalPosition = Position = raw;
		return true;
	}

	void Sweep( Vector3 dir, float distance, bool followingPath )
	{
		var start = Position;
		while ( distance > 0 )
		{
			float step = Math.Min( distance, 8 );
			if ( World.Portable && QueueBehind( dir, step ) || !MoveStep( dir, step, followingPath ) ) break;
			distance -= step;
		}
		if ( World.Portable && (Position - start).WithZ( 0 ).LengthSquared > .0001f )
		{
			motion = (Position - start).WithZ( 0 ).Normal;
			movedAt = Time.Now;
		}
	}

	void Chase( Vector3 delta, float dt )
	{
		delta = delta.WithZ( 0 );
		if ( delta.LengthSquared < 1 ) return;
		var dir = delta.Normal;
		if ( World.Portable ) PhysicalPursuit( Position + delta, dt, false );
		else Sweep( dir, Def.Speed * Def.ChaseFactor * dt, false );
		Face( dir, dt );
		Enter( "chase" );
	}

	void Face( Vector3 dir, float dt )
	{
		float change = (dir.EulerAngles.yaw - Yaw + 540) % 360 - 180;
		Yaw = (Yaw + Math.Clamp( dt * 12, 0, 1 ) * change + 360) % 360;
	}
}
